using System.IO;
using DJCat.Probe;

// 发布以后：DJCat.Probe release <旧版本的 djcat.exe> <截图文件夹> <刚发布的压缩包>
// 用法：DJCat.Probe <shell|settings|home|display|projection|paste|ai|timers|data|store|schedule|auto|shutdown|tray|fonts|update|disguise|tour|press|measure> <djcat.exe> <截图文件夹>
Console.OutputEncoding = System.Text.Encoding.UTF8;
var clock = System.Diagnostics.Stopwatch.StartNew();
if (args is ["drag-source", .. var files]) return PasteProbe.OfferDrag(files); // 它自己启动的那一份
var (what, exe, shots) = (args[0], args[1], args[2]);
Directory.CreateDirectory(shots);
using var target = new Target(exe) { IsOrdinary = what == "paste" };
// 卡死时也要留下截图和日志，不能等 CI 掐掉。
using var watchdog = new Timer(_ =>
{
    Console.WriteLine($"超过 {clock.Elapsed.TotalSeconds:F0} 秒没做完");
    Report();
    Environment.Exit(2);
}, null, TimeSpan.FromSeconds(what switch
{
    "tour" => 420, // 每一页都拍，平常就要五分钟
    "data" or "auto" or "shutdown" or "tray" or "fonts" or "update" or "disguise" => 300,
    "home" => 240, // 读系统图标那一步可能要多等一分钟
    "release" or "measure" => 1200,
    _ => 150,
}), Timeout.InfiniteTimeSpan);
try
{
    Action<Target, string> run = what switch
    {
        "shell" => ShellProbe.Run,
        "settings" => SettingsProbe.Run,
        "home" => HomeProbe.Run,
        "display" => DisplayProbe.Run,
        "projection" => ProjectionProbe.Run,
        "paste" => PasteProbe.Run,
        "timers" => TimersProbe.Run,
        "data" => DataProbe.Run,
        "ai" => AIProbe.Run,
        "store" => StoreProbe.Run,
        "schedule" => ScheduleProbe.Run,
        "auto" => AutoProbe.Run,
        "shutdown" => ShutdownProbe.Run,
        "tray" => TrayProbe.Run,
        "fonts" => FontsProbe.Run,
        "update" => UpdateProbe.Run,
        "disguise" => DisguiseProbe.Run,
        "tour" => TourProbe.Run,
        "press" => PressProbe.Run,
        "measure" => MeasureProbe.Run,
        "release" => (t, s) => ReleaseProbe.Run(t, s, args[3]),
        _ => throw new ProbeFailed($"不认识的探测：{what}"),
    };
    if (what != "shell") Screen.TryResize(1920, 1080);
    run(target, shots);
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
