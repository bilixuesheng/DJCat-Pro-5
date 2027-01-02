using System.Text.Json.Nodes;
using DJCat.Core.Diagnostics;
using DJCat.Core.Network;
using DJCat.Core.Settings;

namespace DJCat.Core.AppStore;

public enum AppWork { None, Downloading, Installing, Launching, Uninstalling }

/// <summary>一个应用的主按钮，卡片和详情页用同一份。</summary>
/// <param name="Percent">下载或安装到百分之几；说不出来时是 0 或 100。</param>
public sealed record MainButton(string Text, bool IsEnabled, AppWork Work = AppWork.None, int Percent = 0)
{
    /// <summary>点了会装上东西，或者正在装。列表里只有它们用主题色，一眼看得出哪些还没装、哪些能更新。</summary>
    public bool IsInstalling => Work is AppWork.Downloading or AppWork.Installing || Work == AppWork.None && Text is "下载" or "更新";
}

/// <summary>
/// 应用市场这一次运行里的状态：目录、正在进行的下载和安装，以及固定到主页的卡片。页面没打开过也在，主页和托盘的卡片靠它执行。
/// 成员都在界面线程上用，费时的事自己放到后台；同一个应用同一时间只做一件事。
/// </summary>
/// <param name="pins">固定到主页的应用（<see cref="PinnedCard"/>）。</param>
/// <param name="downloads">安装包下载到哪个文件夹。</param>
public sealed class StoreSession(ApplicationStore store, InstallLocation location, StoreApi api, ImageCache images, Setting<Json> pins, string downloads, IMessages messages) : IDisposable
{
    /// <summary>同时最多几个应用在下载或安装。</summary>
    private const int MostDownloads = 3;

    private sealed class Job(AppWork work)
    {
        public AppWork Work { get; set; } = work;
        public int Percent { get; set; }
        public CancellationTokenSource Cancel { get; } = new();
    }

    private readonly Dictionary<int, Job> _jobs = [];
    private readonly CancellationTokenSource _stop = new();
    private JsonArray _catalog = [];
    private CancellationTokenSource _images = new();
    private int _reads;

    public StoreApp[] Apps { get; private set; } = [];
    public Advertisement[] Advertisements { get; private set; } = [];
    public bool IsLoading { get; private set; }
    public bool IsLoaded { get; private set; }
    /// <summary>上一次为什么没加载成；成功了是空的。</summary>
    public string Error { get; private set; } = "";
    public bool IsLocationAvailable { get; private set; } = true;
    public string LocationFolder => location.Folder;
    /// <summary>有应用正在下载、安装、卸载或打开。</summary>
    public bool IsWorking => _jobs.Count > 0;

    /// <summary>装着的应用里有能更新的。</summary>
    public bool HasUpdates => Apps.Any(a => a.HasUpdate);

    /// <summary>有安装包正在下载或安装。</summary>
    public bool IsTransferring => _jobs.Values.Any(j => j.Work is AppWork.Downloading or AppWork.Installing);

    /// <summary>有哪些应用、加载到哪一步变了。</summary>
    public event Action? Changed;
    /// <summary>这个应用的主按钮变了。</summary>
    public event Action<int>? WorkChanged;
    /// <summary>这个网址的图片下好了，或者核对过了。</summary>
    public event Action<string>? ImageReady;

    // ---- 目录 ----

    /// <summary>
    /// 程序启动时：装着应用就看一眼目录，好知道有没有更新；没网时隔一阵再试，直到查成或退出。
    /// 没成也不打扰人。目录里的图片等打开页面再下。
    /// </summary>
    public async Task Start(TimeProvider time)
    {
        try { await Retry.Until("检查应用更新", Look, time, _stop.Token); }
        catch (OperationCanceledException) { }

        async Task<bool> Look()
        {
            if (IsLoaded || await Task.Run(() => store.Installed().Count) == 0) return true;
            try { await Read(); }
            catch (Exception e) when (!_stop.IsCancellationRequested)
            {
                Log.Warn($"没能读到应用目录：{e.Message}");
                return false;
            }
            await Reload();
            return true;
        }
    }

    private async Task Read()
    {
        var payload = await api.Catalog(_stop.Token);
        var catalog = payload["apps"]!.AsArray();
        await Task.Run(() => store.SyncManifests(catalog));
        (_catalog, Advertisements) = (catalog, Advertisement.ReadAll(payload["ads"]));
    }

    /// <param name="report">加载完说一声有几个更新。</param>
    public async Task Load(bool report = false)
    {
        if (IsLoading) return;
        (IsLoading, Error) = (true, "");
        Changed?.Invoke();
        try
        {
            await Read();
            IsLoaded = true;
        }
        catch (Exception e)
        {
            if (_stop.IsCancellationRequested) return;
            Error = e.Reason();
            messages.Show(NoticeLevel.Error, "应用目录加载失败", e.Reason(), 5);
        }
        IsLoading = false;
        await Reload();
        if (Error.Length > 0) return;
        if (report)
        {
            var updates = Apps.Count(a => a.HasUpdate);
            messages.Show(updates > 0 ? NoticeLevel.Success : NoticeLevel.Info, "检查完成", updates > 0 ? $"发现 {updates} 个可用更新。" : "已安装的软件均为最新版本。", 3);
        }
        _images.Cancel();
        _images = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        await FetchImages(Apps.Where(a => a.IsListed).Select(a => a.Icon).Concat(Advertisements.Select(a => a.Image)), _images.Token);
    }

    /// <summary>重新读本机装了什么、安装位置在不在。</summary>
    public async Task Reload()
    {
        var turn = ++_reads;
        var catalog = _catalog;
        var (apps, available) = await Task.Run(() => (store.Merge(catalog), location.IsAvailable));
        if (turn != _reads || _stop.IsCancellationRequested) return;
        (Apps, IsLocationAvailable) = (apps, available);
        SyncPins();
        Changed?.Invoke();
    }

    /// <summary>本机没变，只是按钮要重新看一眼：开始迁移了。</summary>
    public void Refresh() => Changed?.Invoke();

    public MainButton ButtonFor(StoreApp app, bool showUpdate)
    {
        if (_jobs.GetValueOrDefault(app.Id) is { } job)
        {
            return job.Work switch
            {
                AppWork.Downloading => new("下载中", true, job.Work, job.Percent),
                AppWork.Installing => new("安装中", true, job.Work, job.Percent),
                AppWork.Launching => new("打开中", false, job.Work),
                _ => new("卸载中", false, job.Work),
            };
        }
        if (location.State == LocationState.Relocating) return new("迁移中", false);
        if (app.Installed is null) return new(app.IsSupported ? "下载" : "不支持", app.IsSupported && IsLocationAvailable);
        if (showUpdate && app.HasUpdate) return new("更新", true);
        return app.Installed.OpenAction is null ? new("未配置打开动作", false) : new("打开", true);
    }

    /// <summary>正在做别的事，或者正在迁移，这时不能动它。</summary>
    public bool IsBusy(int app) => _jobs.ContainsKey(app) || location.State == LocationState.Relocating;

    // ---- 下载、安装、打开、卸载 ----

    /// <summary>点了主按钮：下载途中是取消，有更新时更新，装好的打开，没装的下载。</summary>
    /// <param name="showUpdate">这个按钮上会不会写“更新”；不会的只管打开。</param>
    public async Task Act(StoreApp app, bool showUpdate)
    {
        if (_jobs.GetValueOrDefault(app.Id) is { Work: AppWork.Downloading } job)
        {
            job.Cancel.Cancel();
            return;
        }
        if (IsBusy(app.Id)) return;
        if (app.Installed is { } installed)
        {
            if (!showUpdate || !app.HasUpdate)
            {
                await Open(app);
                return;
            }
            if (await Task.Run(() => store.IsRunning(installed)) &&
                (!await messages.Ask($"更新 {app.Name}", $"{app.Name} 正在运行。下载完成后会先强制关闭它再安装，未保存的内容会丢失。", "更新") || IsBusy(app.Id))) return;
        }
        await Install(app);
    }

    private async Task Install(StoreApp app)
    {
        if (_jobs.Values.Count(j => j.Work is AppWork.Downloading or AppWork.Installing) >= MostDownloads)
        {
            messages.Show(NoticeLevel.Warning, "下载任务已满", $"同时最多下载 {MostDownloads} 个应用", 3);
            return;
        }
        var job = Begin(app.Id, AppWork.Downloading);
        var package = Path.Combine(downloads, $"{app.Id}-{store.Architecture}.zip");
        // Progress<T> 把通知送回界面线程。
        IProgress<(AppWork Work, int Percent)> progress = new Progress<(AppWork Work, int Percent)>(p =>
        {
            if (job.Work != p.Work || job.Percent == p.Percent) return;
            job.Percent = p.Percent;
            WorkChanged?.Invoke(app.Id);
        });
        IProgress<string> retries = new Progress<string>(reason => messages.Show(NoticeLevel.Warning, $"{app.Name} 下载重试", reason, 2));
        InstalledApp? installed = null;
        string? error = null;
        try
        {
            var download = new Download(api.Http, api.Package(app.Id, store.Architecture), package, PackageZip.Check, PackageZip.LargestPackage, app.Sha256);
            download.Progress += p => progress.Report((AppWork.Downloading, p.Total > 0 ? (int)(p.Received * 100 / p.Total) : 0));
            download.Retrying += (_, _, reason) => retries.Report(reason);
            await download.Run(job.Cancel.Token);
            job.Cancel.Token.ThrowIfCancellationRequested();
            (job.Work, job.Percent) = (AppWork.Installing, 0);
            WorkChanged?.Invoke(app.Id);
            var shown = 0;
            installed = await Task.Run(() => store.Install(app, package, _stop.Token, percent =>
            {
                if (percent == shown) return;
                shown = percent;
                progress.Report((AppWork.Installing, percent));
            }));
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Log.Warn($"安装应用失败：{app.Name}", e);
            error = e.Reason();
        }
        var title = job.Work == AppWork.Installing ? "安装失败" : app.Installed is null ? "下载失败" : "更新失败";
        await Task.Run(() => { try { File.Delete(package); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } });
        End(app.Id);
        if (error is not null) messages.Show(NoticeLevel.Error, title, error, 5);
        if (installed is null) return;
        await Reload();
        messages.Show(NoticeLevel.Success, "安装完成", $"{installed.Name} 已安装到 {installed.Folder}。", 4);
    }

    /// <summary>打开应用，或者它的一个 Application Preset。</summary>
    public async Task Open(StoreApp app, StorePreset? preset = null)
    {
        if (IsBusy(app.Id)) return;
        var error = await Do(app.Id, AppWork.Launching, () =>
        {
            var installed = store.Installed().GetValueOrDefault(app.Id);
            if (preset is null) store.Run(installed ?? throw new StoreException("程序文件不存在"));
            else if (installed is null) throw new StoreException("请先安装应用后再打开预设。");
            else store.Run(installed, installed.ActionFor(preset) ?? throw new StoreException("请先更新应用，再打开这个预设。"));
        });
        if (error is not null) messages.Show(NoticeLevel.Error, preset is null ? "无法打开应用" : "无法打开预设", error.Reason(), 4);
    }

    /// <summary>这个文件夹里有没有正被进程守护看着的程序。</summary>
    public Func<string, bool>? IsGuarded { get; set; }

    public async Task Uninstall(StoreApp app)
    {
        if (IsBusy(app.Id) || app.Installed is not { } installed) return;
        var text = $"将删除 {app.Name} 的安装目录，是否继续？";
        if (await Task.Run(() => store.IsRunning(installed))) text += $"\n\n{app.Name} 正在运行，卸载时会被强制关闭，未保存的内容会丢失。";
        if (IsGuarded?.Invoke(installed.Folder) == true) text += $"\n\n{app.Name} 正被进程守护，卸载后守护会停止。";
        if (!await messages.Ask("确认卸载", text, "确定") || IsBusy(app.Id)) return;
        var error = await Do(app.Id, AppWork.Uninstalling, () => store.Uninstall(app.Id));
        if (error is not null)
        {
            messages.Show(NoticeLevel.Error, "卸载失败", error.Reason(), 4);
            return;
        }
        await Reload();
        messages.Show(NoticeLevel.Success, "已卸载", $"{app.Name} 已从本机删除。", 3);
    }

    private Job Begin(int app, AppWork work)
    {
        var job = _jobs[app] = new(work);
        WorkChanged?.Invoke(app);
        return job;
    }

    private void End(int app)
    {
        _jobs.Remove(app);
        WorkChanged?.Invoke(app);
    }

    private async Task<Exception?> Do(int app, AppWork work, Action action)
    {
        Begin(app, work);
        try
        {
            await Task.Run(action);
            return null;
        }
        catch (Exception e)
        {
            Log.Warn($"应用操作失败：{work}", e);
            return e;
        }
        finally
        {
            End(app);
        }
    }

    // ---- 固定到主页 ----

    public PinnedCard[] Pins => PinnedCard.ReadAll(pins.Value);

    public bool IsPinned(int app, int preset = PinnedCard.Direct) => Pins.Any(p => p.App == app && p.Preset == preset);

    /// <summary>固定应用本身或它的一个 Preset；已经固定的取消。</summary>
    public void TogglePin(StoreApp app, StorePreset? preset = null)
    {
        var (cards, id) = (Pins, preset?.Id ?? PinnedCard.Direct);
        if ((preset is null ? app.Installed?.OpenAction : preset.Action ?? []) is not { } action) return;
        pins.Value = PinnedCard.WriteAll(IsPinned(app.Id, id)
            ? cards.Where(c => c.App != app.Id || c.Preset != id)
            : cards.Append(new(app.Id, id, preset?.Title ?? app.Name, preset?.Description ?? app.Description, new(action.ToJsonString()), app.InstallFolder, app.Icon, images.Cached(app.Icon))));
    }

    /// <summary>执行主页或托盘上的一张应用卡片；没成功返回 false，这时说明已经给了，要把主窗口叫出来。</summary>
    public async Task<bool> OpenPinned(PinnedCard card)
    {
        if (_jobs.GetValueOrDefault(card.App) is { Work: AppWork.Launching }) return true;
        if (IsBusy(card.App))
        {
            messages.Show(NoticeLevel.Warning, "应用暂时无法打开", location.State == LocationState.Relocating ? "应用正在迁移，请完成后再试。" : "应用正在下载、安装或卸载，请完成后再试。", 3);
            return false;
        }
        var listed = _catalog.OfType<JsonObject>().Where(o => StoreApp.IdOf(o) == card.App).SelectMany(o => StorePreset.ReadAll(o["presets"])).FirstOrDefault(p => p.Id == card.Preset);
        (string Title, string Text)? notice = null;
        var error = await Do(card.App, AppWork.Launching, () =>
        {
            if (store.Installed().GetValueOrDefault(card.App) is not { } installed)
            {
                notice = location.IsAvailable
                    ? ("应用尚未安装", "请先安装对应应用后再使用主页预设卡片。")
                    : ("应用安装位置不可用", $"「{location.Folder}」现在无法访问。插回对应的磁盘，或在设置里更改应用安装位置。");
                return;
            }
            if (card.Preset == PinnedCard.Direct) store.Run(installed);
            else if ((IsLoaded ? installed.ActionFor(listed) : installed.ActionFor(card)) is { } action) store.Run(installed, action);
            else notice = ("主页卡片已失效", "请在应用详情中重新固定这张预设卡片。");
        });
        if (notice is var (title, text)) messages.Show(NoticeLevel.Warning, title, text, 3);
        else if (error is not null) messages.Show(NoticeLevel.Error, "执行预设失败", error.Reason(), 4);
        return notice is null && error is null;
    }

    /// <summary>目录里改过的名字、说明、图标和链接跟到固定的卡片上；应用或 Preset 没了的不动。</summary>
    private void SyncPins()
    {
        var apps = Apps.ToDictionary(a => a.Id);
        pins.Value = PinnedCard.WriteAll(Pins.Select(card =>
        {
            if (apps.GetValueOrDefault(card.App) is not { } app) return card;
            var preset = app.Presets.FirstOrDefault(p => p.Id == card.Preset);
            if (card.Preset != PinnedCard.Direct && preset is null) return card;
            return card with
            {
                Title = preset?.Title ?? app.Name, Description = preset?.Description ?? app.Description, InstallFolder = app.InstallFolder, IconUrl = app.Icon,
                IconPath = images.Cached(app.Icon) is { Length: > 0 } path ? path : card.IconPath,
                Action = app.IsListed && StorePreset.Live(preset?.Action) is { } live ? new(live.ToJsonString()) : card.Action,
            };
        }));
    }

    // ---- 图片 ----

    /// <summary>缓存里这个网址的图片；没有是空的。</summary>
    public string Image(string address) => images.Cached(address);

    /// <summary>
    /// 固定的卡片用的图片：还在的刷新修改时间，免得七天后被清掉；缺了的在后台补下，失败等下次启动或打开应用市场。启动时和清空缓存以后各做一次。
    /// </summary>
    public async Task RefillPins()
    {
        var cards = Pins;
        var missing = await Task.Run(() =>
        {
            string[] missing = [.. cards.Where(c => c.IconUrl.Length > 0 && !ImageCache.Touch(c.IconPath)).Select(c => c.IconUrl)];
            try { images.Sweep(DateTime.UtcNow); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("清理应用市场图片失败", e); }
            return missing;
        });
        await FetchImages(missing, _stop.Token);
    }

    /// <summary>清空图片和没装完的安装包，再把主页卡片要用的图补回来。<see cref="IsTransferring"/> 时不能调。</summary>
    public async Task ClearImages()
    {
        await Task.Run(images.Clear);
        _ = RefillPins();
    }

    private async Task FetchImages(IEnumerable<string> addresses, CancellationToken cancel)
    {
        IProgress<(string Address, string Path)> ready = new Progress<(string Address, string Path)>(i => OnImage(i.Address, i.Path));
        try
        {
            await Parallel.ForEachAsync(addresses.Where(a => a.Length > 0).Distinct().ToArray(), new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancel }, async (address, stop) =>
            {
                try { ready.Report((address, await images.Get(address, stop).ConfigureAwait(false))); }
                catch (Exception e) when (e is not OperationCanceledException) { Log.Warn($"应用市场图片加载失败（{Path.GetFileName(address)}）", e); }
            });
        }
        catch (OperationCanceledException) { }
    }

    private void OnImage(string address, string path)
    {
        if (_stop.IsCancellationRequested) return;
        pins.Value = PinnedCard.WriteAll(Pins.Select(c => c.IconUrl == address ? c with { IconPath = path } : c));
        // 路径没变也说一声：图可能刚下回原来的位置，还显示着默认图标的要重读。
        ImageReady?.Invoke(address);
    }

    /// <summary>退出时停下来。装到一半的不等：文件夹要么是旧的要么是新的，下次启动收拾。</summary>
    public void Dispose()
    {
        _stop.Cancel();
        foreach (var job in _jobs.Values) job.Cancel.Cancel();
    }
}
