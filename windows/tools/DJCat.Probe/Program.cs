using System.IO;
using DJCat.Probe;

// 用法：DJCat.Probe <shell|settings|home|display|projection|timers> <djcat.exe> <截图文件夹>
Console.OutputEncoding = System.Text.Encoding.UTF8;
var clock = System.Diagnostics.Stopwatch.StartNew();
var (what, exe, shots) = (args[0], args[1], args[2]);
Directory.CreateDirectory(shots);
using var target = new Target(exe);
// 卡死时也要留下截图和日志，不能等 CI 掐掉。
using var watchdog = new Timer(_ =>
{
    Console.WriteLine($"超过 {clock.Elapsed.TotalSeconds:F0} 秒没做完");
    Report();
    Environment.Exit(2);
}, null, TimeSpan.FromSeconds(150), Timeout.InfiniteTimeSpan);
try
{
    switch (what)
    {
        case "shell": ShellProbe.Run(target, shots); break;
        case "settings":
            Screen.TryResize(1920, 1080);
            SettingsProbe.Run(target, shots);
            break;
        case "home":
            Screen.TryResize(1920, 1080);
            HomeProbe.Run(target, shots);
            break;
        case "display":
            Screen.TryResize(1920, 1080);
            DisplayProbe.Run(target, shots);
            break;
        case "projection":
            Screen.TryResize(1920, 1080);
            ProjectionProbe.Run(target, shots);
            break;
        case "timers":
            Screen.TryResize(1920, 1080);
            TimersProbe.Run(target, shots);
            break;
        default: throw new ProbeFailed($"不认识的探测：{what}");
    }
    if (ShellProbe.Failures.Count > 0) throw new ProbeFailed(string.Join("、", ShellProbe.Failures));
    return 0;
}
catch (Exception e)
{
    Console.WriteLine(e is ProbeFailed ? $"失败：{e.Message}" : e.ToString());
    Report();
    return 1;
}

void Report()
{
    try { Screen.Capture().Save(Path.Combine(shots, $"{what}-failed.png")); }
    catch (Exception x) { Console.WriteLine($"截图也没截成：{x.Message}"); }
    Console.WriteLine(target.Log());
}
