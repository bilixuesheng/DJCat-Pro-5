using System.Diagnostics;
using System.IO;
using System.Windows.Automation;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace DJCat.Probe;

internal sealed class ProbeFailed(string message) : Exception(message);

/// <summary>被探测的电教猫：一个进程和它的窗口。</summary>
internal sealed class Target(string exe) : IDisposable
{
    public string Folder => Path.GetDirectoryName(Path.GetFullPath(exe))!;
    public string Data => Path.Combine(Folder, "DJCatPro");
    public string SettingsFile => Path.Combine(Data, "UserConfig.json");
    public Process Process { get; private set; } = null!;
    /// <summary>电教猫连哪个服务端；平时哪里都连不上，不碰线上的。</summary>
    public string Server { get; set; } = "http://127.0.0.1:9";

    /// <summary>发布在哪里；空的时候程序问真的 GitHub 和镜像。</summary>
    public string? Releases { get; set; }

    /// <summary>
    /// 像普通用户那样启动。CI 上的账号是管理员，启动的程序也是，而 WinUI 的拖放在管理员权限下不能用
    /// （https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.uielement.startdragasync）。
    /// </summary>
    public bool IsOrdinary { get; init; }

    public void Start(params string[] arguments) => Process = Launch(arguments);

    public Process Launch(params string[] arguments)
    {
        // 子进程照抄这里的环境变量。
        foreach (var (name, value) in new Dictionary<string, string> { ["DJCATAI_API_BASE_URL"] = Server, ["DJCAT_RELEASES"] = Releases ?? $"{Server}/releases" }) Environment.SetEnvironmentVariable(name, value);
        var program = Path.GetFullPath(exe);
        return IsOrdinary ? Ordinary.Start(program, arguments) : Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = false })!;
    }

    /// <summary>它退出以后自己又打开了一个，以后看那一个。</summary>
    public void Follow()
    {
        var old = Process;
        if (!old.WaitForExit(20_000)) throw new ProbeFailed("没有退出");
        Process = Wait("自己重新打开", () => Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)).FirstOrDefault(p => p.Id != old.Id), 30);
        _ = Process.SafeHandle; // 拿着句柄，退出以后还问得到结果
    }

    /// <summary>这个进程现在看得见的顶层窗口。</summary>
    public unsafe IReadOnlyList<(nint Handle, string Title, RECT Rect)> Windows()
    {
        var found = new List<(nint, string, RECT)>();
        PInvoke.EnumWindows((window, state) =>
        {
            uint id;
            _ = PInvoke.GetWindowThreadProcessId(window, &id);
            if (id != Process.Id || !PInvoke.IsWindowVisible(window)) return true;
            var cloaked = 0; // 还没画好，人看不见
            PInvoke.DwmGetWindowAttribute(window, global::Windows.Win32.Graphics.Dwm.DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, &cloaked, sizeof(int));
            if (cloaked != 0) return true;
            PInvoke.GetWindowRect(window, out var rect);
            if (rect.Width <= 1 || rect.Height <= 1) return true;
            var text = stackalloc char[256];
            var length = PInvoke.GetWindowText(window, text, 256);
            found.Add(((nint)window.Value, new string(text, 0, length), rect));
            return true;
        }, 0);
        return found;
    }

    public nint MainWindow() => Windows().FirstOrDefault(w => w.Title.StartsWith("电教猫") || w.Title == "探测标题").Handle;

    public static AutomationElement Find(nint window, string name, ControlType? type = null, double seconds = 10)
    {
        var root = AutomationElement.FromHandle(window);
        Condition condition = new OrCondition(new PropertyCondition(AutomationElement.NameProperty, name), new PropertyCondition(AutomationElement.AutomationIdProperty, name));
        if (type is not null) condition = new AndCondition(condition, new PropertyCondition(AutomationElement.ControlTypeProperty, type));
        return Wait($"界面上的“{name}”", () => root.FindFirst(TreeScope.Descendants, condition), seconds);
    }

    public static T Wait<T>(string what, Func<T?> look, double seconds = 15)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            if (look() is { } found && !(found is false) && !(found is nint and 0)) return found;
            if (clock.Elapsed.TotalSeconds > seconds) throw new ProbeFailed($"等了 {seconds} 秒没等到：{what}");
            Thread.Sleep(50);
        }
    }

    /// <summary>各程序到现在用掉的处理器时间。</summary>
    public static Dictionary<int, (string Name, TimeSpan Time)> Work()
    {
        var all = new Dictionary<int, (string, TimeSpan)>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            try { all[process.Id] = (process.ProcessName, process.TotalProcessorTime); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { } // 系统自己的不让问，或者刚退出
        }
        return all;
    }

    /// <summary>从那时到现在最忙的几个程序。</summary>
    public static string Busiest(Dictionary<int, (string Name, TimeSpan Time)> before) => string.Join("、", Work()
        .Select(now => (now.Value.Name, Seconds: (now.Value.Time - before.GetValueOrDefault(now.Key).Time).TotalSeconds))
        .OrderByDescending(p => p.Seconds).Take(6).Select(p => $"{p.Name} {p.Seconds:F1} 秒"));

    public string Log() => string.Concat(Directory.Exists(Path.Combine(Data, "Log")) ? Directory.GetFiles(Path.Combine(Data, "Log")).Select(ReadShared) : []);

    private static string ReadShared(string path)
    {
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return reader.ReadToEnd();
    }

    public void Dispose()
    {
        try { if (Process?.HasExited == false) Process.Kill(); }
        catch (InvalidOperationException) { }
    }
}
