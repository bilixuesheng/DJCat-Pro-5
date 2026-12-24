using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace DJCat.Probe;

/// <summary>外壳：主窗口、托盘、单实例、静默启动，以及和 Pro 5 共用的设置文件。</summary>
internal static class ShellProbe
{
    // 像 Pro 5 留下的一份设置：深色、自定义主题色，还有 Pro 6 不认识的内容。
    private const string Settings = """
        {"Personalization": {"ThemeMode": "Dark", "ThemeColorPreset": "自定义", "CustomThemeColor": "#ffc81e5a", "WindowTitle": "探测标题", "BackgroundEffect": "None"},
         "Experimental": {"ShowFrameRate": true}, "HomePage": {"SchemaVersion": 1}}
        """;

    public static void Run(Target target, string shots)
    {
        Directory.CreateDirectory(target.Data);
        File.WriteAllText(target.SettingsFile, Settings);

        var clock = Stopwatch.StartNew();
        target.Start();
        var window = Target.Wait("主窗口", target.MainWindow, 30);
        Console.WriteLine($"启动到主窗口出现：{clock.ElapsedMilliseconds} ms");
        Thread.Sleep(2000);
        var shot = Screen.Capture();
        shot.Save(Path.Combine(shots, "shell-dark.png"));
        var rect = target.Windows().First(w => w.Handle == window).Rect;
        Check("默认大小和 Pro 5 一样", Seen(window) is { Width: 800, Height: 450 }, $"{Seen(window).Width} × {Seen(window).Height}");
        var inside = shot[Math.Clamp(rect.left + 20, 0, shot.Width - 1), Math.Clamp((rect.top + rect.bottom) / 2, 0, shot.Height - 1)]; // 侧边栏
        Check("深色主题", inside.R < 80 && inside.G < 80 && inside.B < 80, $"侧边栏是 {inside}");

        OpenAgain(target);
        Check("再次打开不另开窗口", target.Windows().Count == 1, $"{target.Windows().Count} 个窗口");

        PInvoke.PostMessage(new HWND(window), PInvoke.WM_CLOSE, 0, 0);
        Target.Wait("关闭后窗口藏起来", () => target.MainWindow() == 0);
        Thread.Sleep(500);
        Check("关闭只是藏起来", !target.Process.HasExited);
        OpenAgain(target);
        Target.Wait("再次打开唤起窗口", target.MainWindow);

        QuitFromTray(target);
        var saved = JsonNode.Parse(File.ReadAllText(target.SettingsFile))!;
        Check("不认识的设置留着", (bool?)saved["Experimental"]?["ShowFrameRate"] == true);
        Check("旧设置补上了新项", (int?)saved["HomePage"]?["SchemaVersion"] == 3 && (string?)saved["Personalization"]?["CustomThemeColor"] == "#ffc81e5a");

        target.Start("--silence");
        Thread.Sleep(8000);
        Check("静默启动不显示窗口", !target.Process.HasExited && target.MainWindow() == 0);
        target.Process.Refresh();
        Console.WriteLine($"托盘里的内存：专用 {target.Process.PrivateMemorySize64 / 1048576.0:F1} MB，工作集 {target.Process.WorkingSet64 / 1048576.0:F1} MB");
        QuitFromTray(target);

        // 断电留下的半截文件：能起来，原文件另存。
        File.WriteAllText(target.SettingsFile, "{\"Personalization\": {\"ThemeMo");
        target.Start("--silence");
        Target.Wait("读不懂的设置文件另存", () => File.Exists(target.SettingsFile + ".bad"));
        QuitFromTray(target);

        var log = target.Log();
        Check("日志里没有错误", log.Length > 0 && !log.Contains("| ERROR"), log);
    }

    /// <summary>窗口看得见的那一块，不算外面那圈看不见的边。</summary>
    private static unsafe RECT Seen(nint window)
    {
        RECT seen;
        PInvoke.DwmGetWindowAttribute(new HWND(window), Windows.Win32.Graphics.Dwm.DWMWINDOWATTRIBUTE.DWMWA_EXTENDED_FRAME_BOUNDS, &seen, (uint)sizeof(RECT)).ThrowOnFailure();
        return seen;
    }

    private static void OpenAgain(Target target)
    {
        using var second = target.Launch();
        Check("第二个自己退出", second.WaitForExit(15000) && second.ExitCode == 0);
        Thread.Sleep(500);
    }

    /// <summary>像资源管理器那样告诉托盘图标“右键点了”，再用键盘选最后一项。</summary>
    public static void QuitFromTray(Target target)
    {
        var tray = Target.Wait("托盘", () => (nint)Tray(), 15);
        PInvoke.PostMessage(new HWND(tray), PInvoke.WM_APP + 1, new WPARAM((nuint)(200 << 16 | 200)), new LPARAM((nint)PInvoke.WM_CONTEXTMENU));
        Thread.Sleep(700);
        Input.Key(VIRTUAL_KEY.VK_UP);
        Input.Key(VIRTUAL_KEY.VK_RETURN);
        Check("从托盘退出", target.Process.WaitForExit(10000) && target.Process.ExitCode == 0, target.Process.HasExited ? $"退出代码 {target.Process.ExitCode}" : "还在运行");

        static unsafe nint Tray() => (nint)PInvoke.FindWindow("DJCatPro6Tray", null).Value;
    }

    /// <summary>不对的先记下来，接着往下查：一次跑完能看到所有问题。</summary>
    public static void Check(string what, bool ok, string detail = "")
    {
        if (!ok) Failures.Add(what);
        Console.WriteLine(ok ? $"{what}：通过" : $"{what}：不对。{detail}");
    }

    public static List<string> Failures { get; } = [];
}
