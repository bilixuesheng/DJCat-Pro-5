using System.Diagnostics;
using System.IO;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;

namespace DJCat.Probe;

/// <summary>
/// 打开要多久、占多少内存。Pro 5 和 Pro 6 都能量：放在同一台机器上、用同样的设置各跑一次，数字才能放在一起看（#133）。
/// 只报数字，不判对错。CI 的机器没有显卡，界面由 CPU 画，数字比教室里的电脑大。
/// </summary>
internal static class MeasureProbe
{
    // 任务都停用：到了点真的会做。
    private const string Settings = """
        {
            "Personalization": {"WindowTitle": "探测标题"},
            "HomePage": {"CustomCards": [{"id": "list", "title": "放学清单", "description": "", "icon": {"type": "fluent", "name": "SAVE"}, "actions": [{"id": "1", "type": "delay", "seconds": 7}]}]},
            "Schedule": {
                "Tasks": [{"id": "a", "name": "课间", "time": "10:05:00", "weeks": [0, 1, 2], "type": "系统TTS", "content": "该休息眼睛了", "file": "", "voice": "zh-CN-XiaoxiaoNeural", "repeat": 2, "volume": 80, "enabled": false}],
                "HomeCardTasks": [{"id": "b", "name": "月考", "time": "08:00:00", "weeks": [3], "trigger": "time", "mode": "existing", "operation": "open", "targetKey": "考试倒计时", "targetTitle": "考试倒计时", "actions": [], "enabled": false}]
            }
        }
        """;

    public static void Run(Target target, string shots)
    {
        Directory.CreateDirectory(target.Data); // 有这个文件夹，两个版本都把数据放在程序旁边
        File.WriteAllText(target.SettingsFile, Settings);

        Report("第一次打开", Open(target, () => target.Start()));
        Close(target);
        var again = Enumerable.Range(0, 5).Select(_ =>
        {
            var times = Open(target, () => target.Start());
            Close(target);
            return times;
        }).ToList();
        Report("再打开（5 次的中位数）", (Median(again.Select(t => t.Shown)), Median(again.Select(t => t.Settled))));

        target.Start();
        Target.Wait("主窗口", target.MainWindow, 60);
        Thread.Sleep(20_000);
        Memory("主页开着", target);
        Save("home");
        // 侧边栏的按钮两个版本排得一样：正数从上数，负数从下数。
        foreach (var (name, index) in new[] { ("store", 1), ("credits", -2), ("settings", -1), ("home-again", 0) })
        {
            var frame = Frame(target.MainWindow());
            Input.Click(frame.left + 36, index < 0 ? frame.bottom + 28 + 62 * index : frame.top + 82 + 62 * index);
            Thread.Sleep(4000);
            Save(name);
        }
        Memory("四页都看过", target);

        Hide(target);
        Thread.Sleep(20_000);
        Memory("刚关进托盘", target);
        var (spent, clock) = (Processor(target), Stopwatch.StartNew());
        Thread.Sleep(TimeSpan.FromMinutes(9));
        Console.WriteLine($"藏着的时候：每分钟用 CPU {(Processor(target) - spent).TotalMilliseconds / clock.Elapsed.TotalMinutes:F0} 毫秒");
        Thread.Sleep(TimeSpan.FromMinutes(2)); // 藏满十分钟，两个版本都会交还内存
        Memory("藏了十一分钟", target);
        Report("这时再打开", Open(target, () => target.Launch().Dispose()));
        Save("reopened");
        Close(target);

        target.Start("--silence");
        Thread.Sleep(90_000);
        Memory("静默启动，一直没打开过", target);
        Report("这时打开", Open(target, () => target.Launch().Dispose()));

        void Save(string name) => Screen.Capture().Save(Path.Combine(shots, $"measure-{name}.png"));
    }

    /// <summary>从动手到看得见主窗口、到窗口里的画面不再变，各多少毫秒。</summary>
    private static (double Shown, double Settled) Open(Target target, Action act)
    {
        var clock = Stopwatch.StartNew();
        act();
        nint window;
        while ((window = target.MainWindow()) == 0)
        {
            if (clock.Elapsed.TotalSeconds > 60) throw new ProbeFailed("一分钟没有打开");
            Thread.Sleep(5);
        }
        var shown = clock.Elapsed.TotalMilliseconds;
        var (settled, last) = (shown, Array.Empty<byte>());
        while (clock.Elapsed.TotalMilliseconds < shown + 6000)
        {
            var now = clock.Elapsed.TotalMilliseconds;
            var frame = Frame(window);
            var pixels = Screen.Capture().Crop(frame.left + 20, frame.top + 20, frame.right - 20, frame.bottom - 20).Pixels;
            if (!pixels.AsSpan().SequenceEqual(last)) (settled, last) = (now, pixels);
            Thread.Sleep(5);
        }
        return (shown, settled);
    }

    private static void Close(Target target)
    {
        target.Process.Kill();
        target.Process.WaitForExit();
        Thread.Sleep(1000);
    }

    private static void Hide(Target target)
    {
        PInvoke.PostMessage((HWND)target.MainWindow(), PInvoke.WM_CLOSE, 0, 0);
        Target.Wait("关进托盘", () => target.MainWindow() == 0);
    }

    private static void Report(string what, (double Shown, double Settled) times) => Console.WriteLine($"{what}：{times.Shown:F0} 毫秒看得见窗口，{times.Settled:F0} 毫秒画面定住");

    /// <summary>「专用」是它向系统要的全部，修剪也不会变小；任务管理器里的「内存」是工作集里专用的那部分。</summary>
    private static void Memory(string what, Target target)
    {
        target.Process.Refresh();
        using var counter = new PerformanceCounter("Process", "Working Set - Private", target.Process.ProcessName, readOnly: true);
        Console.WriteLine($"{what}：专用 {MB(target.Process.PrivateMemorySize64)}，工作集 {MB(target.Process.WorkingSet64)}，任务管理器里 {MB(counter.RawValue)}");
        static string MB(long bytes) => $"{bytes / 1048576.0:F0} MB";
    }

    private static TimeSpan Processor(Target target)
    {
        target.Process.Refresh();
        return target.Process.TotalProcessorTime;
    }

    private static double Median(IEnumerable<double> values) => values.Order().ElementAt(2);

    /// <summary>窗口看得见的边，不含四周透明的那一圈。</summary>
    private static unsafe RECT Frame(nint window)
    {
        RECT frame;
        PInvoke.DwmGetWindowAttribute((HWND)window, DWMWINDOWATTRIBUTE.DWMWA_EXTENDED_FRAME_BOUNDS, &frame, (uint)sizeof(RECT));
        return frame;
    }
}
