using System.Diagnostics;
using System.IO;
using System.Windows.Automation;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace DJCat.Probe;

/// <summary>标题栏的返回按钮按住时什么样，和系统“设置”里的那个一帧一帧地比。</summary>
internal static class PressProbe
{
    private const string Settings = """
        {"Personalization": {"ThemeMode": "Light", "BackgroundEffect": "None"}, "HomePage": {"SchemaVersion": 3}}
        """;

    public static void Run(Target target, string shots)
    {
        Directory.CreateDirectory(target.Data);
        File.WriteAllText(target.SettingsFile, Settings);
        var ui = new Ui(target, shots, "press");
        ui.Start();
        ui.Tap("设置", ControlType.RadioButton);
        foreach (var isTouch in new[] { false, true })
        {
            ui.Tap("个性化", ControlType.Button);
            ui.Tap("外观", ControlType.Button);
            ui.Find("应用主题");
            Thread.Sleep(1000);
            // 样式名写错时 WinUI 不报错，悄悄换成 Windows 10 的老样子：直角，箭头不动。
            var (idle, held) = Hold("ours", ui.Find("返回", ControlType.Button), isTouch);
            if (held > idle - 3) throw new ProbeFailed($"按住返回按钮，箭头没有缩短：{idle} → {held}");
            ui.Tap("返回", ControlType.Button); // 每轮回到最上面一级
            Thread.Sleep(800);
        }
        ShellProbe.QuitFromTray(target);

        foreach (var page in new[] { "ms-settings:display", "ms-settings:about", "ms-settings:notifications" })
        {
            Process.Start(new ProcessStartInfo(page) { UseShellExecute = true });
            Thread.Sleep(4000);
        }
        Screen.Capture().Save(Path.Combine(shots, "windows.png"));
        var window = AutomationElement.RootElement.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "ApplicationFrameWindow")).Cast<AutomationElement>().FirstOrDefault(w => !w.Current.IsOffscreen)
            ?? throw new ProbeFailed("系统的“设置”没打开");
        PInvoke.SetForegroundWindow(new HWND(window.Current.NativeWindowHandle));
        var buttons = window.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)).Cast<AutomationElement>().ToList();
        foreach (var b in buttons.Take(12)) Console.WriteLine($"“设置”里的按钮：{b.Current.Name}（{b.Current.AutomationId}）{b.Current.BoundingRectangle}，{(b.Current.IsEnabled ? "能点" : "不能点")}");
        foreach (var isTouch in new[] { false, true })
            Hold("windows", buttons.First(b => b.Current.Name.Contains("Back")), isTouch);

        // 按住之前和按住之后箭头各有多宽
        (int Idle, int Held) Hold(string whose, AutomationElement button, bool isTouch)
        {
            var widths = new List<int>();
            var (x, y) = Ui.Center(button);
            var size = button.Current.BoundingRectangle;
            var (left, top, w, h) = (Math.Max(0, x - 48), Math.Max(0, y - 30), 96, 100); // 连着下面的提示
            Shot Look() => Screen.Capture(left, top, w, h);
            Input.Move(x + 500, y + 300);
            Thread.Sleep(800);
            if (!isTouch) Save("1-hover", Recording.Of(() => { Input.Move(x, y); Input.Nudge(); }, 1600, Look));
            Save("2-press", Recording.Of(() => { if (isTouch) Touch.Down(x, y); else Input.Down(); }, 1500, Look));
            Screen.Capture().Save(Path.Combine(shots, $"{whose}-{(isTouch ? "touch" : "mouse")}-held.png"));
            var (idle, held) = (widths[0], widths[^1]);
            Save("3-release", Recording.Of(() => { if (isTouch) Touch.Up(); else Input.Up(); }, 900, Look));
            return (idle, held);

            void Save(string step, Recording recording)
            {
                var name = $"{whose}-{(isTouch ? "touch" : "mouse")}-{step}";
                recording.SaveSheet(Path.Combine(shots, name + ".png"), 288);
                Console.WriteLine($"{name}：按钮 {size}，{recording.Frames.Count} 帧");
                byte[]? last = null;
                foreach (var (time, shot) in recording.Frames)
                {
                    if (last is not null && shot.Pixels.AsSpan().SequenceEqual(last)) continue;
                    last = shot.Pixels;
                    var (cx, cy) = (x - left, y - top);
                    var plate = shot[cx - (int)size.Width / 2 + 5, cy];
                    var dark = (from ax in Enumerable.Range(cx - 12, 24) from ay in Enumerable.Range(cy - 10, 20) let p = shot[ax, ay] where plate.G - p.G > 60 select (ax: ax - cx, ay: ay - cy, weight: plate.G - p.G)).ToList();
                    if (dark.Count > 0) widths.Add(dark.Max(d => d.ax) - dark.Min(d => d.ax) + 1);
                    Console.WriteLine(dark.Count == 0 ? $"  {time,5:F0} ms 底 {plate}" : $"  {time,5:F0} ms 底 {plate}，箭头 x {dark.Min(d => d.ax)}～{dark.Max(d => d.ax)}，y {dark.Min(d => d.ay)}～{dark.Max(d => d.ay)}，重心 {dark.Sum(d => (double)d.ax * d.weight) / dark.Sum(d => d.weight):F2}，最深 {dark.Max(d => d.weight)}");
                }
            }
        }
    }
}
