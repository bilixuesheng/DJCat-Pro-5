namespace DJCat.Core.AppStore;

/// <summary>应用市场要 Windows 做的事。都可能要等，在后台线程里调。</summary>
public interface IAppHost
{
    /// <summary>以普通权限启动；程序非要管理员权限不可时返回 null。</summary>
    IRunningApp? Start(string program, IReadOnlyList<string> arguments, string folder);

    /// <summary>弹 UAC 以管理员身份启动，等到有答复才返回；点了「否」返回 null。</summary>
    IRunningApp? StartElevated(string program, IReadOnlyList<string> arguments, string folder);

    /// <summary>把它的窗口叫到前面来，不等结果。</summary>
    void Focus(IRunningApp app);

    /// <summary>用系统默认的程序打开一个网址或协议。</summary>
    void Open(string address);

    /// <summary>让 <paramref name="target"/> 也指到这个文件，不占地方；硬链接做不了时复制一份。</summary>
    void Link(string source, string target);

    /// <summary>有没有可执行文件在 <paramref name="folder"/> 下面的进程。</summary>
    bool IsRunningUnder(string folder) => ProgramsUnder(folder).Count > 0;

    /// <summary>可执行文件在这个文件夹下面的程序，不含自己。</summary>
    IReadOnlyList<string> ProgramsUnder(string folder);

    /// <summary>强制关闭可执行文件在 <paramref name="folder"/> 下面的进程，返回关不掉的。</summary>
    IReadOnlyList<Survivor> CloseUnder(string folder);
}

public interface IRunningApp
{
    bool HasExited { get; }
    /// <summary>强制结束，等它退出。结束不了也不抛异常。</summary>
    void Kill();
}

/// <summary>关不掉的进程。</summary>
/// <param name="IsElevated">以管理员身份运行，电教猫没有权限关。</param>
public sealed record Survivor(string Program, bool IsElevated)
{
    public string Advice => $"有程序无法关闭：{Path.GetFileName(Program)}。{(IsElevated ? "它以管理员身份运行，" : "")}请手动退出后重试。";
}
