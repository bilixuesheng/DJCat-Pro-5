using DJCat.Core.Storage;
using DJCat.Platform;

namespace DJCat.App.Shell;

/// <summary>数据目录的杂事：清缓存、打开日志、换存储模式。</summary>
/// <param name="quit">退出程序。</param>
internal sealed class Housekeeping(DataFolder folder, AppCache cache, Action quit)
{
    public DataFolder Folder => folder;
    public AppCache Cache => cache;

    public void OpenLogs()
    {
        Directory.CreateDirectory(folder.Logs);
        ActionRunner.Open(folder.Logs);
    }

    /// <summary>退出程序，数据在退出的最后搬。</summary>
    public void SwitchStorage()
    {
        Program.MoveDataTo = folder.Other(Program.LocalAppData);
        quit();
    }
}
