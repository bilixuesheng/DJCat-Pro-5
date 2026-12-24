using DJCat.Core.Storage;
using DJCat.Platform;

namespace DJCat.App.Shell;

/// <summary>数据目录的杂事：清缓存、打开日志、换存储模式。</summary>
/// <param name="quit">退出程序。</param>
internal sealed class Housekeeping(DataFolder folder, AppCache cache, StorageSwitch storage, Action quit)
{
    public StorageSwitch Storage => storage;
    public AppCache Cache => cache;

    public void OpenLogs()
    {
        Directory.CreateDirectory(folder.Logs);
        ActionRunner.Open(folder.Logs);
    }

    /// <summary>检查、问过以后退出程序，数据在退出的最后搬，搬完自己再打开。</summary>
    public async Task SwitchStorage()
    {
        if (!await storage.Prepare()) return;
        Program.Switching = storage;
        quit();
    }
}
