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
        Environment.SetEnvironmentVariable("DJCAT_RELEASE_SECONDS", "1");
        Try("只发关闭消息", "", "None", touchUi: false, collect: false);
        Try("只发关闭消息，有材质", "", "Mica", touchUi: false, collect: false);
        Try("只发关闭消息，先清空内容", "content", "None", touchUi: false, collect: false);
        Try("用过自动化接口", "", "None", touchUi: true, collect: false);
        Try("用过自动化接口，放了手", "", "None", touchUi: true, collect: true);
        Try("用过自动化接口，放了手，先清空内容", "content", "None", touchUi: true, collect: true);

        void Try(string what, string variant, string effect, bool touchUi, bool collect)
        {
            Environment.SetEnvironmentVariable("DJCAT_LEAK", variant);
            if (Directory.Exists(target.Data)) Directory.Delete(target.Data, true);
            Directory.CreateDirectory(target.Data);
            File.WriteAllText(target.SettingsFile, $$$"""{"Personalization": {"ThemeMode": "Light", "BackgroundEffect": "{{{effect}}}"}, "HomePage": {"SchemaVersion": 3}, "Software": {"Geometry": "300,60,1100,900"} }""");
            target.Start();
            Console.WriteLine($"—— {what}");
            for (var i = 0; i < 4; i++)
            {
                var window = Target.Wait("主窗口", target.MainWindow, 30);
                Thread.Sleep(1000);
                if (touchUi) Look(window);
                if (collect) for (var j = 0; j < 3; j++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }
                var count = Trims();
                PInvoke.PostMessage((HWND)window, PInvoke.WM_CLOSE, 0, 0);
                Target.Wait("交还内存", () => Trims() > count, 20);
                Console.WriteLine(target.Log().Split('\n').Last(line => line.Contains("交还内存")).TrimEnd());
                target.Launch().WaitForExit();
            }
            target.Process.Kill();
            target.Process.WaitForExit();
            Thread.Sleep(500);
        }

        static void Look(nint window) => AutomationElement.FromHandle(window).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "没有这个"));

        int Trims() => target.Log().Split("交还内存").Length - 1;
    }
}
