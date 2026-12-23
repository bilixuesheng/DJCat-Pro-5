using System.IO;
using System.Windows.Automation;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace DJCat.Probe;

/// <summary>临时的：分清关掉的主窗口是谁拿着不放。</summary>
internal static class LeakProbe
{
    public static void Run(Target target, string shots)
    {
        Environment.SetEnvironmentVariable("DJCAT_RELEASE_SECONDS", "3");
        Try("去过全屏投送", "", ("全屏投送", ControlType.Button));
        Try("去过关于", "", ("设置", ControlType.RadioButton), ("关于", ControlType.Button));
        Try("清过缓存，弹过通知", "", ("设置", ControlType.RadioButton), ("应用", ControlType.Button), ("清除缓存", ControlType.Button), ("清除", ControlType.Button));
        Try("开关过开机启动", "", ("设置", ControlType.RadioButton), ("应用", ControlType.Button), ("开机启动", ControlType.Button));
        Try("去过定时播报", "", ("定时播报", ControlType.Button), ("添加播报任务", ControlType.Button), ("添加", ControlType.Button));
        Try("去过应用下载", "", ("应用下载", ControlType.RadioButton));

        void Try(string what, string variant, params (string Name, ControlType Type)[] visits)
        {
            Environment.SetEnvironmentVariable("DJCAT_LEAK", variant);
            if (Directory.Exists(target.Data)) Directory.Delete(target.Data, true);
            Directory.CreateDirectory(Path.Combine(target.Data, "AppStoreCache"));
            File.WriteAllBytes(Path.Combine(target.Data, "AppStoreCache", "a.png"), new byte[300_000]);
            File.WriteAllText(target.SettingsFile, """{"Personalization": {"ThemeMode": "Light", "BackgroundEffect": "None"}, "HomePage": {"SchemaVersion": 3}, "Software": {"Geometry": "300,60,1100,900"} }""");
            target.Start();
            Console.WriteLine($"—— {what}");
            for (var i = 0; i < 4; i++)
            {
                var window = Target.Wait("主窗口", target.MainWindow, 30);
                Thread.Sleep(2000);
                if (i == 0) foreach (var (name, type) in visits)
                {
                    var found = Target.Find(window, name, type);
                    if (found.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var select)) ((SelectionItemPattern)select).Select();
                    else if (found.TryGetCurrentPattern(TogglePattern.Pattern, out var toggle)) ((TogglePattern)toggle).Toggle();
                    else ((InvokePattern)found.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                    Thread.Sleep(700);
                }
                for (var j = 0; j < 3; j++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }
                var count = Trims();
                if (variant == "mouse" && i == 0)
                {
                    var rect = target.Windows().First(w => w.Handle == window).Rect;
                    Input.Click(rect.right - 20, rect.top + 20);
                }
                else PInvoke.PostMessage((HWND)window, PInvoke.WM_CLOSE, 0, 0);
                Target.Wait("交还内存", () => Trims() > count, 20);
                Console.WriteLine(target.Log().Split('\n').Last(line => line.Contains("交还内存")).TrimEnd());
                target.Launch().WaitForExit();
            }
            target.Process.Kill();
            target.Process.WaitForExit();
            Thread.Sleep(500);
        }

        int Trims() => target.Log().Split("交还内存").Length - 1;
    }
}
