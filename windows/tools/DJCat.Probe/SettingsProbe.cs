using System.IO;
using System.Windows.Automation;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;
using static DJCat.Probe.ShellProbe;

namespace DJCat.Probe;

/// <summary>设置页：用手指进出各级，改外观当场生效，滚动位置和窗口位置记得住。</summary>
internal static class SettingsProbe
{
    private const string Settings = """
        {"Personalization": {"ThemeMode": "Light", "ThemeColorPreset": "树人绿", "BackgroundEffect": "None"}, "HomePage": {"SchemaVersion": 3}}
        """;

    public static void Run(Target target, string shots)
    {
        Directory.CreateDirectory(target.Data);
        File.WriteAllText(target.SettingsFile, Settings);
        var ui = new Ui(target, shots, "settings");
        ui.Start();
        ui.Save("home");

        ui.Tap("设置", ControlType.RadioButton);
        ui.Find("全屏投送");
        ui.Save("root");

        var drill = Recording.Of(() => ui.Tap("全屏投送", ControlType.Button), 700);
        drill.SaveSheet(Path.Combine(shots, "drill.png"));
        ui.Find("显示任务栏");
        ui.Save("projection");
        Check("进了下一级，焦点没跑进搜索框", !Ui.IsTyping);

        // 从开关上起滑：页面滚动，开关不动。
        var toggle = Ui.Center(ui.Find("全屏时置顶", ControlType.Button));
        Touch.Drag(toggle.X, toggle.Y, toggle.X, toggle.Y - 150);
        Thread.Sleep(800);
        var scrolled = ui.Scrolled();
        Check("从开关上滑动页面会滚", scrolled > 1, $"滚到 {scrolled:F1}%");
        Check("从开关上滑动不会拨动它", ui.Toggle("全屏时置顶") == ToggleState.Off);
        ui.Save("projection-scrolled");

        // 点得到的开关能拨动，设置跟着存。
        ui.Scroll(100);
        ui.Tap("退出前询问", ControlType.Button);
        Target.Wait("开关存盘", () => (bool?)ui.Saved("Broadcast", "ConfirmBeforeClose") == false);

        // 去下一级再回来，停在原来的地方。
        ui.Scroll(0);
        ui.Tap("背景", ControlType.Button);
        ui.Find("背景类型");
        Check("用不上的卡片藏着", !ui.Exists("背景颜色") && !ui.Exists("图片缩放模式"));
        ui.Pick("背景类型", "纯色");
        ui.Find("背景颜色");
        Check("只出现纯色的那一项", !ui.Exists("图片缩放模式"));
        ui.Save("background");
        ui.Tap("全屏投送");
        ui.Find("显示任务栏");
        ui.Scroll(60);
        var before = ui.Scrolled();
        ui.Tap("设置", ControlType.RadioButton); // 已经在设置页，再点一下没有影响
        ui.Tap("主页", ControlType.RadioButton);
        Thread.Sleep(900);
        ui.Tap("设置", ControlType.RadioButton);
        ui.Find("显示任务栏");
        Thread.Sleep(900); // 主页还在淡出时，先找到的是它的滚动条
        Check("切页再回来停在原处", Math.Abs(ui.Scrolled() - before) < 1, $"{before:F1}% → {ui.Scrolled():F1}%");

        // 标题栏里的返回按钮一级一级往回走，走到最上面就没有了；Alt+← 和它一样。
        ui.Save("back");
        ui.Tap("返回", ControlType.Button);
        ui.Find("个性化", ControlType.Button);
        Target.Wait("最上面一级没有返回按钮", () => !ui.Exists("返回"));
        ui.Tap("个性化", ControlType.Button);
        ui.Tap("外观", ControlType.Button);
        ui.Find("应用主题");
        Input.Key(VIRTUAL_KEY.VK_LEFT, VIRTUAL_KEY.VK_MENU);
        ui.Find("主页横幅", ControlType.Button);
        ui.Tap("设置", ControlType.Button); // 面包屑里的那个；侧边栏的是 RadioButton
        ui.Find("个性化");
        ui.Tap("个性化", ControlType.Button);
        ui.Tap("外观", ControlType.Button);
        ui.Find("应用主题");
        ui.Pick("应用主题", "深色");
        Target.Wait("换成深色", () => Middle() is { R: < 80, G: < 80, B: < 80 });
        ui.Save("appearance-dark");
        ((ExpandCollapsePattern)ui.Find("应用主题色").GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
        Thread.Sleep(600);
        ((SelectionItemPattern)ui.Find("预设: 系统蓝", ControlType.RadioButton).GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Target.Wait("主题色存盘", () => (string?)ui.Saved("Personalization", "ThemeColorPreset") == "系统蓝");
        Thread.Sleep(500);
        ui.Save("theme-color");
        ui.Pick("窗口背景透明材质", "Acrylic");
        Thread.Sleep(800);
        ui.Save("acrylic");
        ui.Type("自定义窗口标题", "探测标题");
        Target.Wait("标题当场换", () => target.Windows().Any(w => w.Title == "探测标题"));

        // 窗口摆到别处，退出后再开还在那里。
        PInvoke.SetWindowPos(new HWND(ui.Window), default, 300, 200, 1100, 700, SET_WINDOW_POS_FLAGS.SWP_NOZORDER);
        Thread.Sleep(500);
        ui.Save("wide");
        PInvoke.PostMessage(new HWND(ui.Window), PInvoke.WM_CLOSE, 0, 0);
        Target.Wait("窗口藏起来", () => target.MainWindow() == 0);
        QuitFromTray(target);
        ui.Start();
        var rect = target.Windows().First(w => w.Handle == ui.Window).Rect;
        Check("位置和大小记得住", (rect.left, rect.top, rect.Width, rect.Height) == (300, 200, 1100, 700), $"{rect.left},{rect.top} {rect.Width} × {rect.Height}");
        QuitFromTray(target);
        var log = target.Log();
        Check("日志里没有错误", !log.Contains("| ERROR"), log);

        (byte R, byte G, byte B) Middle()
        {
            var r = target.Windows().First(w => w.Handle == ui.Window).Rect;
            return Screen.Pixel(r.left + 12, r.bottom - 100); // 侧边栏空着的地方
        }
    }
}
