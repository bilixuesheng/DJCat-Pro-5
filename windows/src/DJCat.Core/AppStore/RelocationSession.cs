using DJCat.Core.Diagnostics;
using DJCat.Core.Home;
using DJCat.Core.Settings;
using DJCat.Core.Storage;

namespace DJCat.Core.AppStore;

public enum RelocationStep { Moving, Succeeded, Failed }

/// <summary>Relocation Toast 上写什么。</summary>
/// <param name="Percent">没有百分比（同一个盘直接改名）是 null。</param>
public sealed record RelocationNotice(RelocationStep Step, string Title, string Text, double? Percent = null);

/// <summary>
/// 更改 Application Install Location 的流程：检查新位置、按需取得权限、确认，再在后台搬，全程只有一处在做。确认之前不碰任何进程和应用。
/// 成员都在界面线程上用。
/// </summary>
/// <param name="grant">以管理员身份给本机所有用户取得一个文件夹的修改权限；UAC 里点了「否」是 null。在后台线程里调。</param>
public sealed class RelocationSession(InstallLocation location, AppStoreSettings settings, SettingsFile file, DataFolder data, StoreSession store, IAppHost host, IMessages messages, Func<string, bool?> grant)
{
    private readonly CancellationTokenSource _stop = new();

    public InstallLocation Location => location;

    /// <summary>试两边是不是同一个盘。</summary>
    internal Func<string, string, bool> IsSameVolume { get; init; } = Relocation.IsSameVolume;
    internal Func<string, long> FreeSpace { get; init; } = FolderCopy.FreeSpace;

    /// <summary>搬到哪里了；最后一次通知以后不再变。</summary>
    public event Action<RelocationNotice>? Noticed;

    /// <summary>换到 <paramref name="target"/>；空的是「重置」回默认位置。</summary>
    public async Task Change(string target)
    {
        if (location.State != LocationState.Idle) return;
        var (isReset, source) = (target.Length == 0, location.Folder);
        if (isReset) target = location.Standard;
        if (Relocation.IsSame(target, source)) return;
        if (!isReset && Relocation.Problem(target, source, data.App, data.Root) is { } problem)
        {
            messages.Show(NoticeLevel.Error, "无法使用这个文件夹", problem, 5);
            return;
        }
        if (IsStoreBusy()) return;
        var isAvailable = location.IsAvailable;
        if (!isAvailable && !await messages.Ask("当前安装位置不可用", $"「{source}」现在无法访问，其中的应用不会被迁移。更改后，电教猫将不再识别它们。", "仍然更改")) return;
        location.State = LocationState.Checking;
        try
        {
            if (!await MakeWritable(target) || await Check(source, target, isAvailable) is not { } plan) return;
            if (plan.Folders.Length > 0) await Move(source, target, isReset, plan);
            else
            {
                Commit(isReset ? "" : target, null);
                messages.Show(NoticeLevel.Success, "应用安装位置已更改", location.Folder, 3);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("更改应用安装位置失败", e);
            messages.Show(NoticeLevel.Error, "无法更改应用安装位置", e.Reason(), 5);
        }
        finally { location.State = LocationState.Idle; }
        await store.Reload();
    }

    private bool IsStoreBusy()
    {
        if (store.IsWorking) messages.Show(NoticeLevel.Warning, "暂时不能更改", "有应用正在下载、安装、卸载或打开，请完成后再更改安装位置。", 4);
        return store.IsWorking;
    }

    /// <summary>没有写入权限时问要不要取得；最后写不进去或不要了是 false，说明已经给了。</summary>
    private async Task<bool> MakeWritable(string target)
    {
        var (isWritable, isEmpty) = await Task.Run(() => (Relocation.IsWritable(target), Relocation.IsEmpty(target)));
        if (isWritable) return true;
        if (Relocation.IsSystem(target))
        {
            messages.Show(NoticeLevel.Error, "没有写入权限", $"电教猫没有写入「{target}」的权限。这是系统文件夹，电教猫不会为它取得权限，请换一个文件夹。", 5);
            return false;
        }
        var text = $"电教猫没有写入「{target}」的权限。是否以管理员身份为本机所有用户取得这个文件夹的修改权限？取得后，普通权限的电教猫也能在这里安装和更新应用。";
        if (!isEmpty) text += "\n\n该文件夹里已有的文件也会对本机所有用户开放修改。";
        if (!await messages.Ask("没有写入权限", text, "取得权限")) return false;
        var granted = await Task.Run(() => grant(target) is { } done ? done && Relocation.IsWritable(target) : (bool?)null);
        if (granted == false) messages.Show(NoticeLevel.Error, "仍无法写入该文件夹", "可能是只读磁盘，或被其他软件限制。已取消更改。", 5);
        return granted == true;
    }

    /// <param name="Total">要复制多少字节；同一个盘直接改名，是 0。</param>
    private sealed record Plan(string[] Folders, long Total);

    /// <summary>看看要搬什么、搬不搬得过去，再问一次；不搬是 null，说明已经给了。</summary>
    private async Task<Plan?> Check(string source, string target, bool isAvailable)
    {
        var (apps, conflicts, total, free, running) = await Task.Run(() =>
        {
            var apps = isAvailable ? Relocation.Applications(source) : [];
            string[] conflicts = [.. apps.Select(a => a.InstallFolder).Where(f => Path.Exists(Path.Combine(target, f)))];
            // 跨盘才占额外的空间，确认之前就量好，免得关掉程序、复制到一半才发现装不下。
            var isCopied = apps.Length > 0 && conflicts.Length == 0 && !IsSameVolume(source, target);
            var total = isCopied ? Math.Max(1, apps.Sum(a => FolderCopy.SizeOf(a.Folder))) : 0;
            return (apps, conflicts, total, isCopied ? FreeSpace(target) : 0, apps.Where(a => host.IsRunningUnder(a.Folder)).Select(a => a.Name).ToArray());
        });
        if (conflicts.Length > 0)
        {
            messages.Show(NoticeLevel.Error, "新位置已有同名文件夹", $"新位置已有同名文件夹：{string.Join("、", conflicts)}。请换一个文件夹，或先移走这些文件夹。", 5);
            return null;
        }
        if (total > free)
        {
            messages.Show(NoticeLevel.Error, "磁盘空间不足", $"新位置所在磁盘空间不足：需要 {AppCache.Describe(total)}，可用 {AppCache.Describe(free)}。", 5);
            return null;
        }
        var plan = new Plan([.. apps.Select(a => a.InstallFolder)], total);
        if (apps.Length == 0) return plan;
        var text = $"即将把 {apps.Length} 个应用{(total > 0 ? $"（共 {AppCache.Describe(total)}）" : "")}迁移到「{target}」。";
        return await messages.Ask("迁移已安装的应用", text + Closing(running), "开始迁移") && !IsStoreBusy() ? plan : null;
    }

    /// <summary>确认框里接着说的：哪些应用开着，开始后会被关掉。没有就是空的。</summary>
    internal static string Closing(string[] running) =>
        running.Length == 0 ? "" : "\n\n以下应用正在运行，开始后会被强制关闭，未保存的内容会丢失：\n" + string.Join("\n", running.Select(name => $"· {name}"));

    private async Task Move(string source, string target, bool isReset, Plan plan)
    {
        var journal = new RelocationJournal(source, target, new(plan.Folders), Guid.NewGuid().ToString("N"));
        settings.Relocation.Value = journal.Write();
        location.State = LocationState.Relocating;
        store.Refresh();
        var size = AppCache.Describe(plan.Total);
        Report(0);
        IProgress<long> progress = new Progress<long>(Report);
        var reported = 0L;
        try
        {
            await Task.Run(() =>
            {
                file.Flush(); // 记录落了盘才动文件
                Relocation.Move(journal, plan.Total, host, done =>
                {
                    if (Environment.TickCount64 - reported < 100) return;
                    reported = Environment.TickCount64;
                    progress.Report(done);
                }, _stop.Token);
            });
        }
        catch (Exception e) when (e is RelocationException or IOException or UnauthorizedAccessException)
        {
            if (_stop.IsCancellationRequested) return; // 正在退出，剩下的下次启动收尾
            Log.Error("应用迁移失败", e);
            if (e is not RelocationException { IsClean: false }) settings.Relocation.Value = RelocationJournal.None;
            Noticed?.Invoke(new(RelocationStep.Failed, "应用迁移失败", (e is RelocationException ? e.Message : e.Reason().TrimEnd('。', '.') + "。") + "应用仍在原位置。"));
            return;
        }
        Commit(isReset ? "" : target, journal);
        location.State = LocationState.Cleaning;
        Noticed?.Invoke(new(RelocationStep.Succeeded, "应用迁移完成", $"已将 {plan.Folders.Length} 个应用迁移到「{location.Folder}」。"));
        await store.Reload();
        try
        {
            var left = await Task.Run(() =>
            {
                file.Flush(); // 新位置落了盘才删旧的
                return Relocation.RemoveOld(journal);
            });
            settings.Relocation.Value = RelocationJournal.None;
            if (left.Length > 0) messages.Show(NoticeLevel.Warning, "部分旧文件没有删掉", $"它们正被其他程序占用，可以稍后手动删除：{source}", 6);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("新的安装位置还没存进盘，旧文件留到下次启动再删", e); }

        void Report(long done)
        {
            if (location.State != LocationState.Relocating) return; // 排着队的进度，已经搬完了
            Noticed?.Invoke(plan.Total == 0
                ? new(RelocationStep.Moving, "正在迁移应用", $"正在移动 {plan.Folders.Length} 个应用…")
                : new(RelocationStep.Moving, "正在迁移应用", $"已复制 {AppCache.Describe(done)} / {size}", Math.Min(100, done * 100.0 / plan.Total)));
        }
    }

    /// <summary>改成新位置。应用真的搬过去了的，设置里落在旧位置下面的路径（主页卡片里“启动程序”的）一起改。</summary>
    private void Commit(string folder, RelocationJournal? moved)
    {
        if (moved is not null) file.Rewrite(node => StorageMigration.Rebase(node, moved.Source, moved.Target), settings.InstallLocation, settings.Relocation);
        settings.InstallLocation.Value = folder;
    }

    /// <summary>启动时：上次搬到一半就退出或断电的，收尾到其中一边。</summary>
    public async Task Recover()
    {
        if (settings.Relocation.Value.Equals(RelocationJournal.None)) return;
        if (RelocationJournal.Read(settings.Relocation.Value) is { } journal)
        {
            var isCommitted = Relocation.IsSame(location.Folder, journal.Target);
            location.State = isCommitted ? LocationState.Cleaning : LocationState.Relocating;
            var isDone = await Task.Run(() => Relocation.Finish(journal, isCommitted));
            location.State = LocationState.Idle;
            Log.Info($"上次的应用迁移{(isDone ? "已收尾" : "还没收完，下次启动再试")}：{journal.Source} → {journal.Target}");
            await store.Reload();
            if (!isDone) return;
        }
        settings.Relocation.Value = RelocationJournal.None;
    }

    /// <summary>退出时停下来，不等搬到一半的文件。</summary>
    public void Stop() => _stop.Cancel();
}
