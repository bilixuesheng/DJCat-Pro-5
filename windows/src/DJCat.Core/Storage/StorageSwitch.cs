using DJCat.Core.AppStore;

namespace DJCat.Core.Storage;

/// <summary>切换存储模式之前的检查和确认，界面还在的时候做。答应了才退出程序，由 <see cref="StorageMigration"/> 搬。</summary>
/// <param name="target">数据要搬到哪里。</param>
public sealed class StorageSwitch(DataFolder folder, string target, StoreSession store, InstallLocation location, IAppHost host, IMessages messages)
{
    internal Func<string, long> FreeSpace { get; init; } = FolderCopy.FreeSpace;

    public DataFolder Folder => folder;
    public string Target => target;

    /// <summary>要搬多少字节，检查过才知道。</summary>
    public long Size { get; private set; }

    /// <summary>现在是哪一种，会换成哪一种。</summary>
    public (string Now, string Other) Modes => folder.IsPortable ? ("便携版", "安装版") : ("安装版", "便携版");

    /// <returns>都备好了，可以退出去搬；不行或者不要了是 false，说明已经给了。</returns>
    public async Task<bool> Prepare()
    {
        if (IsBusy()) return false;
        var (parent, title) = (Path.GetDirectoryName(target)!, $"无法切换到{Modes.Other}");
        var (isWritable, size, free, running) = await Task.Run(() => (Relocation.IsWritable(parent), FolderCopy.SizeOf(folder.Root), FreeSpace(parent),
            Relocation.Applications(folder.Programs).Where(a => host.IsRunningUnder(a.Folder)).Select(a => a.Name).ToArray()));
        Size = size;
        if (!isWritable || size > free)
        {
            messages.Show(NoticeLevel.Error, title, isWritable ? $"磁盘空间不足：需要 {AppCache.Describe(size)}，可用 {AppCache.Describe(free)}。" : $"电教猫没有写入「{parent}」的权限。", 5);
            return false;
        }
        var text = $"全部数据（{AppCache.Describe(size)}）会复制到「{target}」。复制时电教猫会关闭，完成后自动重新打开。\n\n原来的数据会留着，确认没问题后可以自己删掉。{RelocationSession.Closing(running)}";
        if (!await messages.Ask($"切换到{Modes.Other}", text, "切换") || IsBusy()) return false;
        if (await Task.Run(() => host.CloseUnder(folder.Root)) is not { Count: > 0 } left) return true;
        messages.Show(NoticeLevel.Error, title, left[0].Advice, 5);
        return false;
    }

    private bool IsBusy()
    {
        if (!store.IsWorking && location.State == LocationState.Idle) return false;
        messages.Show(NoticeLevel.Warning, "暂时不能切换", "有应用正在下载、安装、卸载、打开或迁移，请完成后再切换。", 4);
        return true;
    }
}
