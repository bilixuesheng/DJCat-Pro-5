using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.Shell;
using static DJCat.Probe.ShellProbe;

namespace DJCat.Probe;

/// <summary>托盘：菜单里有哪些行、从哪里弹出来、点了做什么，跟着主页变，自定义图标，资源管理器重启以后还在。</summary>
internal static class TrayProbe
{
    public static void Run(Target target, string shots)
    {
        // Server 2022 默认把新图标收起来，这里让它直接放在任务栏上。
        Registry.SetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer", "EnableAutoTray", 0);
        var pictures = Directory.CreateTempSubdirectory().FullName;
        string green = Path.Combine(pictures, "绿.svg"), red = Path.Combine(pictures, "红.png");
        File.WriteAllText(green, """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 40 20"><rect width="40" height="20" fill="#00a000"/></svg>""");
        SaveRed(red);

        Directory.CreateDirectory(target.Data);
        Write(new JsonObject { ["LeftClickAction"] = "ShowMenu", ["HomeCardKeys"] = new JsonArray("custom:slow", "全屏时钟", "app:没了") });
        var ui = new Ui(target, shots, "tray");
        ui.Start();

        // 里面有什么。
        var menu = Open(target);
        Check("菜单里的行", Rows(menu) == "主页 关闭定时播报 关闭自动任务 关闭定时关机 全屏时钟 等一会儿 退出程序", Rows(menu));
        Thread.Sleep(400);
        ui.Save("menu");
        Near("菜单", menu, IconRect());
        Input.Key(VIRTUAL_KEY.VK_ESCAPE);
        Gone("按 Esc 收起来");
        Choose(Open(target), "关闭定时播报");
        Target.Wait("总开关关了", () => (bool?)ui.Saved("Schedule", "BroadcastTasksEnabled") == false);
        menu = Open(target, leftClick: true);
        Check("左键也能弹菜单，总开关的字跟着变", Rows(menu).StartsWith("主页 开启定时播报 关闭自动任务"), Rows(menu));
        Choose(menu, "开启定时播报");
        Target.Wait("总开关又开了", () => (bool?)ui.Saved("Schedule", "BroadcastTasksEnabled") != false);

        // 点别处收起来。
        using (var desk = new Desk())
        {
            Open(target);
            Input.Click(Screen.Width - 300, 300); // 主窗口和菜单都不在这里
            Gone("点别处收起来");
            Thread.Sleep(300);
            Check("看不见的窗口不挡点击", desk.Clicks > 0, $"{desk.Clicks} 次");
        }

        // 卡片：时钟直接打开；正在运行的自定义卡片先问。
        PInvoke.PostMessage(new HWND(ui.Window), PInvoke.WM_CLOSE, 0, 0);
        Target.Wait("主窗口藏起来", () => target.MainWindow() == 0);
        Choose(Open(target), "全屏时钟");
        var clock = Target.Wait("时钟", () => target.Windows().FirstOrDefault(w => w.Title == "全屏时钟").Handle);
        Thread.Sleep(900);
        Press(clock, "关闭");
        Thread.Sleep(300);
        if (target.Windows().Any(w => w.Title == "全屏时钟")) TimersProbe.Confirm(target, "关闭");
        Target.Wait("时钟关了", () => target.Windows().All(w => w.Title != "全屏时钟"));
        Choose(Open(target), "等一会儿");
        Thread.Sleep(500);
        Choose(Open(target), "等一会儿");
        ui.Reopen();
        ui.Find("卡片正在运行");
        ui.Save("ask");
        ui.Tap("取消", ControlType.Button);
        Thread.Sleep(600);

        // 设置：收进二级菜单，从主页删掉的卡片菜单里也没有了。
        ui.Tap("设置");
        ui.Tap("个性化", ControlType.Button);
        ui.Tap("系统托盘", ControlType.Button);
        Thread.Sleep(500);
        ui.Save("settings");
        Flip("放入二级菜单");
        Flip("考试倒计时");
        ui.Save("settings-cards");
        Target.Wait("存进设置", () => ui.Saved("Tray", "HomeCardKeys") is JsonArray keys && string.Join(",", keys.Select(k => (string?)k)) == "考试倒计时,全屏时钟,custom:slow" && (bool?)ui.Saved("Tray", "HomeCardsInSubmenu") == true);
        menu = Open(target);
        Check("卡片收在二级菜单里", Rows(menu) == "主页 关闭定时播报 关闭自动任务 关闭定时关机 主页卡片 退出程序", Rows(menu));
        Thread.Sleep(500);
        var (x, y) = Ui.Center(Target.Find(menu, "主页卡片", ControlType.MenuItem));
        Touch.Tap(x, y);
        Thread.Sleep(700);
        ui.Save("submenu");
        Console.WriteLine($"二级菜单：{string.Join("；", target.Windows().Select(w => $"{w.Title} {w.Rect.Width}×{w.Rect.Height}"))}，前台 {Desk.Foreground()}，菜单 {menu}");
        Target.Wait("二级菜单里的考试倒计时", () => target.Windows().Select(w => AutomationElement.FromHandle(w.Handle).FindFirst(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.NameProperty, "考试倒计时"), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem)))).FirstOrDefault(e => e is not null));
        Input.Key(VIRTUAL_KEY.VK_ESCAPE);
        Input.Key(VIRTUAL_KEY.VK_ESCAPE);
        Gone("二级菜单也收起来");
        ui.Bring();
        ui.Tap("主页", ControlType.RadioButton);
        ui.Tap("调整卡片顺序", ControlType.Button);
        ui.Tap("删除考试倒计时", ControlType.Button);
        Target.Wait("菜单忘掉删了的卡片", () => ui.Saved("Tray", "HomeCardKeys") is JsonArray { Count: 2 });

        // 资源管理器重启以后图标还在；真的用手指点它。
        foreach (var explorer in Process.GetProcessesByName("explorer")) explorer.Kill();
        Thread.Sleep(3000);
        if (Process.GetProcessesByName("explorer").Length == 0) Process.Start("explorer.exe");
        Target.Wait("任务栏回来", () => Desk.FindClass("Shell_TrayWnd"), 30);
        Promote();
        var icon = Target.Wait("图标回到任务栏", () => IconRect() is { Width: > 0 } rect ? (object)rect : null, 20) is Rectangle found ? found : default;
        Thread.Sleep(2000);
        icon = IconRect();
        ui.Save("taskbar");
        Console.WriteLine($"图标在 {icon}，屏幕 {Screen.Width}×{Screen.Height}");
        if (icon.Top >= Screen.Height - 100 && Desk.ClassAt(icon.X + icon.Width / 2, icon.Y + icon.Height / 2) is "Shell_TrayWnd")
        {
            Input.Move(200, 200); // 指针在别处，手指点图标
            Touch.Tap(icon.X + icon.Width / 2, icon.Y + icon.Height / 2);
            menu = Menu(target, "手指点托盘图标");
            Thread.Sleep(500);
            ui.Save("touch");
            Near("手指点出的菜单", menu, icon);
            Input.Key(VIRTUAL_KEY.VK_ESCAPE);
            Gone("收起来");
        }
        else Console.WriteLine("图标收起来了，不试真的点它");

        // 自定义图标：窗口用 SVG，托盘用一张竖长的 PNG。
        QuitFromTray(target);
        Write(new JsonObject { ["IconSource"] = "自定义", ["IconPath"] = red }, new() { ["ApplicationIconSource"] = "自定义", ["ApplicationIconPath"] = green });
        ui.Start();
        var big = Icon(ui.Window, big: true);
        Check("窗口图标是选的 SVG", Is(big, big.Width / 2, big.Height / 2, 0, 160, 0) && big.Pixels[3] == 0, $"{big[big.Width / 2, big.Height / 2]}，左上角透明度 {big.Pixels[3]}");
        var bar = target.Windows().First(w => w.Handle == ui.Window).Rect;
        var shot = Screen.Capture();
        Check("标题栏上也是", Enumerable.Range(bar.left, 60).Any(x => Is(shot, x, bar.top + 24, 0, 160, 0)));
        Open(target);
        Thread.Sleep(500);
        ui.Save("custom");
        shot = Screen.Capture();
        Check("菜单里的“主页”和托盘图标一样", Enumerable.Range(0, shot.Width * (shot.Height - 60)).Any(i => Is(shot, i % shot.Width, i / shot.Width, 220, 0, 0)));
        Input.Key(VIRTUAL_KEY.VK_ESCAPE);
        Gone("收起来");
        QuitFromTray(target);

        var log = target.Log();
        Check("日志里没有错误", !log.Contains("| ERROR") && !log.Contains("图标用不了"), log);

        void Write(JsonObject tray, JsonObject? personalization = null)
        {
            personalization ??= [];
            (personalization["ThemeMode"], personalization["ThemeColorPreset"], personalization["BackgroundEffect"]) = ("Light", "系统蓝", "None");
            File.WriteAllText(target.SettingsFile, new JsonObject
            {
                ["Personalization"] = personalization, ["Tray"] = tray, ["Software"] = new JsonObject { ["Geometry"] = "300,60,1100,900" },
                ["HomePage"] = new JsonObject
                {
                    ["SchemaVersion"] = 3,
                    ["CustomCards"] = new JsonArray(new JsonObject
                    {
                        ["id"] = "slow", ["title"] = "等一会儿", ["description"] = "", ["icon"] = new JsonObject { ["type"] = "fluent", ["name"] = "SAVE" },
                        ["actions"] = new JsonArray(new JsonObject { ["id"] = "1", ["type"] = "delay", ["seconds"] = 20 }),
                    }),
                },
            }.ToJsonString());
        }

        void Flip(string name)
        {
            ui.Reveal(name);
            ui.Tap(name, ControlType.Button);
            Thread.Sleep(300);
        }

        void Gone(string what) => Target.Wait(what, () => target.Windows().All(w => w.Title != "托盘菜单"));
    }

    /// <summary>像资源管理器那样告诉托盘图标“点了”，返回弹出来的菜单所在的窗口。</summary>
    public static nint Open(Target target, bool leftClick = false)
    {
        var tray = Target.Wait("托盘", () => Desk.FindClass("DJCatPro6Tray"), 15);
        PInvoke.PostMessage(new HWND(tray), PInvoke.WM_APP + 1, new WPARAM(200 << 16 | 200), new LPARAM((nint)(leftClick ? PInvoke.NIN_SELECT : PInvoke.WM_CONTEXTMENU)));
        return Menu(target, "托盘菜单");
    }

    private static nint Menu(Target target, string what)
    {
        var window = Target.Wait(what, () => target.Windows().FirstOrDefault(w => w.Title == "托盘菜单").Handle);
        Target.Find(window, "退出程序", ControlType.MenuItem);
        return window;
    }

    public static void Choose(nint menu, string item) => ((InvokePattern)Target.Find(menu, item, ControlType.MenuItem).GetCurrentPattern(InvokePattern.Pattern)).Invoke();

    private static string Rows(nint menu) => string.Join(' ', Items(menu).Select(i => i.Current.Name));

    private static IEnumerable<AutomationElement> Items(nint menu) => AutomationElement.FromHandle(menu).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem)).Cast<AutomationElement>();

    /// <summary>菜单贴着图标，也没盖住任务栏。</summary>
    private static void Near(string what, nint menu, Rectangle icon)
    {
        var bounds = Items(menu).Select(i => i.Current.BoundingRectangle).Aggregate(System.Windows.Rect.Union);
        var middle = icon.X + icon.Width / 2.0;
        Check($"{what}在图标旁边", icon.Width > 0 && Math.Abs(Math.Clamp(middle, bounds.Left, bounds.Right) - middle) < 60 && bounds.Bottom <= System.Windows.SystemParameters.WorkArea.Bottom + 4 && System.Windows.SystemParameters.WorkArea.Bottom - bounds.Bottom < 60, $"菜单 {bounds}，图标 {icon}，工作区到 {System.Windows.SystemParameters.WorkArea.Bottom}");
    }

    /// <summary>托盘图标在屏幕上的位置，不在是空的。</summary>
    private static unsafe Rectangle IconRect()
    {
        var id = new NOTIFYICONIDENTIFIER { cbSize = (uint)sizeof(NOTIFYICONIDENTIFIER), hWnd = new(Desk.FindClass("DJCatPro6Tray")), uID = 1 };
        return PInvoke.Shell_NotifyIconGetRect(id, out var r).Succeeded ? Rectangle.FromLTRB(r.left, r.top, r.right, r.bottom) : default;
    }

    /// <summary>Win11 的“其他系统托盘图标”：让电教猫的图标直接显示在任务栏上。</summary>
    private static void Promote()
    {
        using var all = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings");
        foreach (var name in all?.GetSubKeyNames() ?? [])
        {
            using var one = all!.OpenSubKey(name, writable: true)!;
            if ((one.GetValue("ExecutablePath") as string)?.EndsWith("djcat.exe") == true) one.SetValue("IsPromoted", 1);
        }
    }

    private static void Press(nint window, string button)
    {
        var (x, y) = Ui.Center(Target.Find(window, button, ControlType.Button));
        Input.Click(x, y);
    }

    /// <summary>窗口的图标，任务栏和 Alt+Tab 用的就是它。</summary>
    private static Shot Icon(nint window, bool big)
    {
        var icon = Target.Wait("窗口图标", () => PInvoke.SendMessage(new HWND(window), PInvoke.WM_GETICON, new WPARAM(big ? 1u : 0u), 0).Value);
        var picture = new FormatConvertedBitmap(Imaging.CreateBitmapSourceFromHIcon(icon, System.Windows.Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()), PixelFormats.Bgra32, null, 0);
        var pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
        picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
        return new(picture.PixelWidth, picture.PixelHeight, pixels);
    }

    private static bool Is(Shot shot, int x, int y, int r, int g, int b) => shot[x, y] is var p && Math.Abs(p.R - r) < 12 && Math.Abs(p.G - g) < 12 && Math.Abs(p.B - b) < 12;

    public static void SaveRed(string path)
    {
        const int width = 40, height = 80;
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4) (pixels[i + 2], pixels[i + 3]) = (220, 255);
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4)) } };
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
