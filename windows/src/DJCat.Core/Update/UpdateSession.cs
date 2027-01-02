using DJCat.Core.AppStore;
using DJCat.Core.Diagnostics;
using DJCat.Core.Network;

namespace DJCat.Core.Update;

public enum UpdateStep
{
    /// <summary>没查过、查过没有新的，或者没查成。</summary>
    Idle,
    Checking,
    /// <summary>有新版本，还没下载，或者没下载成。</summary>
    Available,
    Downloading,
    /// <summary>下好了，正在核对和解开；只下变了的文件时，接下来可能还要再下完整的包。</summary>
    Unpacking,
    /// <summary>已经解好核对过，点一下就能换。</summary>
    Ready,
    /// <summary>交给更新器了，电教猫马上退出。</summary>
    Installing,
}

/// <summary>
/// Client Update 从检查到交给更新器，全程只有一处在做；设置里的卡片和主窗口的提示看的是同一份。
/// 成员都在界面线程上用，通知也在那里。
/// </summary>
/// <param name="disguise">反弹窗拦截开着时的伪装产品名，更新器给新版本也换上，省一次重启；关着是 null。</param>
public sealed class UpdateSession(UpdateApi api, Mirrors mirrors, HttpClient http, UpdateFolder folder, IAppHost host, IMessages messages, TimeProvider time, Func<string?> disguise)
{
    private readonly CancellationTokenSource _stop = new();
    private CancellationTokenSource? _download;
    private Task _cleared = Task.CompletedTask; // 正在删上次剩下的，删完才能往里下
    private bool _news;

    public UpdateStep Step { get; private set; }

    /// <summary>可以更新到的那一版；没有是 null。</summary>
    public Release? Release { get; private set; }

    /// <summary>上次查成的时间。</summary>
    public DateTimeOffset? CheckedAt { get; private set; }

    /// <summary>上一步没成的原因；成了是空的。</summary>
    public string Problem { get; private set; } = "";

    public DownloadProgress Progress { get; private set; }

    /// <summary>断了以后第几次重来；没断过是 0。</summary>
    public int Retrying { get; private set; }

    /// <summary>解到百分之几。</summary>
    public int Unpacked { get; private set; }

    public event Action? Changed;

    /// <summary>接下来会关掉从程序文件夹运行的程序。</summary>
    public event Action? Closing;

    /// <summary>更新器在等着，该马上退出了。</summary>
    public event Action? Handed;

    /// <summary>有没有还没告诉人的进展：查到新版本、下好了，或者没下成。问过一次就算告诉了。</summary>
    public bool TakeNews()
    {
        var news = _news;
        _news = false;
        return news;
    }

    /// <summary>程序启动时：删掉上次剩下的；<paramref name="check"/> 就查一次，查不到隔一阵再查，直到查成或退出。</summary>
    public async Task Start(bool check)
    {
        await (_cleared = Task.Run(folder.Clear));
        if (check) await Retry.Until("检查更新", async () =>
        {
            await Check();
            return CheckedAt is not null || Step != UpdateStep.Idle;
        }, time, _stop.Token);
    }

    public async Task Check()
    {
        if (Step != UpdateStep.Idle) return;
        Go(UpdateStep.Checking);
        try
        {
            Release = await api.Newer(_stop.Token);
            CheckedAt = time.GetLocalNow();
            _news = Release is not null;
            Go(Release is null ? UpdateStep.Idle : UpdateStep.Available);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            Log.Warn($"检查更新失败：{e.Message}");
            Go(UpdateStep.Idle, e.Reason());
        }
    }

    /// <summary>下载、核对、解开：先试着只下变了的文件，做不成就下整个包。没成的连残留一起删完才算结束，但删着的时候已经可以重试。</summary>
    public async Task Download()
    {
        if (Step != UpdateStep.Available || Release is not { } release) return;
        using var cancel = _download = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        (Progress, Retrying, Unpacked) = (default, 0, 0);
        Go(UpdateStep.Downloading);
        try
        {
            await _cleared;
            if (!await Piecemeal(release.Version, cancel.Token)) await Whole(release, cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            _news = true;
            Go(UpdateStep.Ready);
        }
        catch (OperationCanceledException) { Go(UpdateStep.Available); }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or StoreException)
        {
            Log.Error($"下载 {release.Version} 失败", e);
            _news = true;
            Go(UpdateStep.Available, e.Reason());
        }
        finally
        {
            _download = null;
            if (Step != UpdateStep.Ready) await (_cleared = Task.Run(folder.Clear));
        }
    }

    /// <summary>从更新服务器下整个包。</summary>
    private async Task Whole(Release release, CancellationToken cancel)
    {
        if (!await api.HasPackage(release, cancel)) throw new IOException("GitHub 和镜像都没能下载，更新服务器上还没有这个版本，请过一阵再试");
        await Fetch(release.Address, release.Sha256, PackageZip.Check, 3, cancel);
        IProgress<int> unpacked = Report<int>(UpdateStep.Unpacking, n => Unpacked = n);
        Go(UpdateStep.Unpacking);
        await Task.Run(() => folder.Unpack(unpacked.Report, cancel), CancellationToken.None);
    }

    /// <summary>从 GitHub 和镜像只下变了的文件，拼出完整的新版本；做不成返回 false，原因记在日志里。</summary>
    private async Task<bool> Piecemeal(string version, CancellationToken cancel)
    {
        await using var sources = mirrors.Offering(version, cancel).GetAsyncEnumerator(cancel);
        try
        {
            if (!await sources.MoveNextAsync()) return false;
            await FromFastest(list => list.Changes);
            Go(UpdateStep.Unpacking);
            var (files, left) = await Task.Run(() => folder.Assemble(host.Link, cancel), CancellationToken.None);
            if (left.Count > 0)
            {
                Progress = default;
                Go(UpdateStep.Downloading);
                await FromFastest(list => list.Package);
                Go(UpdateStep.Unpacking);
                await Task.Run(() => folder.Extract(left, cancel), CancellationToken.None);
            }
            await Task.Run(() => folder.Verify(files, cancel), CancellationToken.None);
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException or StoreException)
        {
            cancel.ThrowIfCancellationRequested();
            Log.Warn("只下变了的文件没成，改下整个包", e);
            Progress = default;
            Go(UpdateStep.Downloading);
            return false;
        }

        // 谁先答复先用谁；给的不对或者断了就换下一个。
        async Task FromFastest(Func<ReleaseList, string> package)
        {
            for (var more = true; more; more = await sources.MoveNextAsync())
            {
                var ((root, list), name) = (sources.Current, package(sources.Current.List));
                try
                {
                    await Fetch(root + name, list.Sha256.GetValueOrDefault(name) ?? throw new IOException($"这一版没有 {name}"), _ => { }, 0, cancel);
                    Log.Info($"从 {root} 下载了 {name}");
                    return;
                }
                catch (Exception e) when (e is HttpRequestException or IOException)
                {
                    cancel.ThrowIfCancellationRequested();
                    Log.Warn($"从 {root} 下载 {name} 没成：{e.Message}");
                }
            }
            throw new IOException("GitHub 和镜像都没能下载");
        }
    }

    private Task Fetch(string address, string? sha256, Action<string> check, int retries, CancellationToken cancel)
    {
        var (progress, retrying) = (Report<DownloadProgress>(UpdateStep.Downloading, p => (Progress, Retrying) = (p, 0)), Report<int>(UpdateStep.Downloading, n => (Progress, Retrying) = (default, n)));
        var download = new Download(http, address, folder.Zip, check, UpdateFolder.Limit, sha256) { Retries = retries };
        download.Progress += progress.Report;
        download.Retrying += (n, _, reason) =>
        {
            Log.Warn($"下载更新断了，第 {n} 次重来：{reason}");
            retrying.Report(n);
        };
        return download.Run(cancel);
    }

    /// <summary>把后台的进展送回界面线程；晚到的不能改掉后面的步骤。</summary>
    private IProgress<T> Report<T>(UpdateStep step, Action<T> change) => new Progress<T>(value =>
    {
        if (Step != step) return;
        change(value);
        Changed?.Invoke();
    });

    public void Cancel() => _download?.Cancel();

    /// <summary>换上新版本：关掉从程序文件夹运行的程序，交给更新器，它等电教猫退出后换掉文件夹、再打开。</summary>
    public async Task Install()
    {
        if (Step != UpdateStep.Ready) return;
        // 便携版里应用市场装的应用就在程序文件夹里，开着时换不了。
        var running = await Task.Run(() => host.ProgramsUnder(folder.App).Select(p => Path.GetFileName(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
        if (running.Length > 0 && !await messages.Ask("安装更新", $"以下程序从电教猫的文件夹里运行，安装更新前会被强制关闭，没保存的内容会丢失：\n{string.Join('\n', running.Select(p => $"· {p}"))}", "安装更新")) return;
        if (Step != UpdateStep.Ready) return;
        Go(UpdateStep.Installing);
        Closing?.Invoke();
        try
        {
            string[] name = disguise() is { } on ? [on] : [];
            await Task.Run(() =>
            {
                // 还关不掉的交给更新器，它换不了文件夹时会说明被占用。
                if (host.CloseUnder(folder.App) is { Count: > 0 } left) Log.Warn($"更新前没能关掉 {string.Join('、', left.Select(s => s.Program))}");
                if (host.Start(folder.Updater, [Environment.ProcessId.ToString(), folder.App, Environment.ProcessPath!, folder.Staged, .. name], Path.GetTempPath()) is null) throw new IOException("更新程序需要管理员权限");
            });
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception)
        {
            Log.Error("更新器没能启动", e);
            Go(UpdateStep.Ready, e.Reason());
            return;
        }
        Handed?.Invoke();
    }

    /// <summary>退出：停下正在做的。</summary>
    public void Stop() => _stop.Cancel();

    private void Go(UpdateStep step, string problem = "")
    {
        (Step, Problem) = (step, problem);
        Changed?.Invoke();
    }
}
