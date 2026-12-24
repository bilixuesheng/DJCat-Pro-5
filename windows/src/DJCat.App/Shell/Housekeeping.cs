using DJCat.Core.Storage;
using DJCat.Platform;

namespace DJCat.App.Shell;

/// <summary>数据目录的杂事：清缓存、打开日志、换存储模式。</summary>
/// <param name="move">停下别的，把数据搬过去，再重新打开程序。</param>
internal sealed class Housekeeping(DataFolder folder, AppCache cache, StorageSwitch storage, Action move)
{
    public StorageSwitch Storage => storage;
    public AppCache Cache => cache;

    public void OpenLogs()
    {
        Directory.CreateDirectory(folder.Logs);
        ActionRunner.Open(folder.Logs);
    }

    /// <summary>检查、问过以后才搬。</summary>
    public async Task SwitchStorage()
    {
        if (await storage.Prepare()) move();
    }
}
