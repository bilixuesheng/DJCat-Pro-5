using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Automation;
using Windows.Win32;
using Windows.Win32.Foundation;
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
        target.Start();
        var window = Target.Wait("主窗口", target.MainWindow, 30);
        Thread.Sleep(1500);
        Save("home");

        Tap("设置", ControlType.RadioButton);
        See("全屏投送");
        Save("root");

        var drill = Recording.Of(() => Tap("全屏投送", ControlType.Button), 700);
        drill.SaveSheet(Path.Combine(shots, "drill.png"));
        See("显示任务栏");
        Save("projection");

        // 从开关上起滑：页面滚动，开关不动。
        var toggle = Center(Target.Find(window, "全屏时置顶", ControlType.Button));
        Touch.Drag(toggle.X, toggle.Y, toggle.X, toggle.Y - 150);
        Thread.Sleep(800);
        var scrolled = Scrolled();
        Check("从开关上滑动页面会滚", scrolled > 1, $"滚到 {scrolled:F1}%");
        Check("从开关上滑动不会拨动它", Toggle("全屏时置顶") == ToggleState.Off);
        Save("projection-scrolled");

        // 点得到的开关能拨动，设置跟着存。
        Scroll(100);
        Tap("退出前询问", ControlType.Button);
        Target.Wait("开关存盘", () => (bool?)Saved("Broadcast", "ConfirmBeforeClose") == false);

        // 去下一级再回来，停在原来的地方。
        Scroll(0);
        Tap("背景", ControlType.Button);
        See("背景类型");
        Check("用不上的卡片藏着", !Exists("背景颜色") && !Exists("图片缩放模式"));
        Pick("背景类型", "纯色");
        See("背景颜色");
        Check("只出现纯色的那一项", !Exists("图片缩放模式"));
        Save("background");
        Tap("全屏投送");
        See("显示任务栏");
        Scroll(60);
        var before = Scrolled();
        Tap("设置", ControlType.RadioButton); // 已经在设置页，再点一下没有影响
        Tap("主页", ControlType.RadioButton);
        Thread.Sleep(900);
        Tap("设置", ControlType.RadioButton);
        See("显示任务栏");
        Check("切页再回来停在原处", Math.Abs(Scrolled() - before) < 1, $"{before:F1}% → {Scrolled():F1}%");

        Tap("设置", ControlType.Button); // 面包屑里的那个；侧边栏的是 RadioButton
        See("个性化");
        Tap("个性化", ControlType.Button);
        Tap("外观", ControlType.Button);
        See("应用主题");
        Pick("应用主题", "深色");
        Target.Wait("换成深色", () => Middle() is { R: < 80, G: < 80, B: < 80 });
        Save("appearance-dark");
        ((ExpandCollapsePattern)Target.Find(window, "应用主题色").GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
        Thread.Sleep(600);
        ((SelectionItemPattern)Target.Find(window, "预设: 系统蓝", ControlType.RadioButton).GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Target.Wait("主题色存盘", () => (string?)Saved("Personalization", "ThemeColorPreset") == "系统蓝");
        Thread.Sleep(500);
        Save("theme-color");
        Pick("窗口背景透明材质", "Acrylic");
        Thread.Sleep(800);
        Save("acrylic");
        ((ValuePattern)Target.Find(window, "自定义窗口标题", ControlType.Edit).GetCurrentPattern(ValuePattern.Pattern)).SetValue("探测标题");
        Target.Wait("标题当场换", () => target.Windows().Any(w => w.Title == "探测标题"));

        // 窗口摆到别处，退出后再开还在那里。
        PInvoke.SetWindowPos(new HWND(window), default, 300, 200, 1100, 700, SET_WINDOW_POS_FLAGS.SWP_NOZORDER);
        Thread.Sleep(500);
        Save("wide");
        PInvoke.PostMessage(new HWND(window), PInvoke.WM_CLOSE, 0, 0);
        Target.Wait("窗口藏起来", () => target.MainWindow() == 0);
        QuitFromTray(target);
        target.Start();
        window = Target.Wait("主窗口", target.MainWindow, 30);
        Thread.Sleep(1000);
        var rect = target.Windows().First(w => w.Handle == window).Rect;
        Check("位置和大小记得住", (rect.left, rect.top, rect.Width, rect.Height) == (300, 200, 1100, 700), $"{rect.left},{rect.top} {rect.Width} × {rect.Height}");
        QuitFromTray(target);
        var log = target.Log();
        Check("日志里没有错误", !log.Contains("| ERROR"), log);

        void Save(string name)
        {
            Thread.Sleep(500);
            Screen.Capture().Save(Path.Combine(shots, $"settings-{name}.png"));
        }

        void See(string name) => Target.Find(window, name);

        bool Exists(string name) => AutomationElement.FromHandle(window).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, name)) is not null;

        void Tap(string name, ControlType? type = null)
        {
            Thread.Sleep(350); // 等推移停下
            var (x, y) = Center(Target.Find(window, name, type));
            Touch.Tap(x, y);
        }

        ToggleState Toggle(string name) => ((TogglePattern)Target.Find(window, name, ControlType.Button).GetCurrentPattern(TogglePattern.Pattern)).Current.ToggleState;

        void Pick(string box, string item)
        {
            var combo = Target.Find(window, box, ControlType.ComboBox);
            ((ExpandCollapsePattern)combo.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
            var option = Target.Wait($"选项“{item}”", () => combo.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, item))
                ?? AutomationElement.FromHandle(window).FindFirst(TreeScope.Descendants, new AndCondition(new PropertyCondition(AutomationElement.NameProperty, item), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem))));
            ((SelectionItemPattern)option.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
            Thread.Sleep(300);
            ((ExpandCollapsePattern)combo.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Collapse();
            Thread.Sleep(300);
        }

        ScrollPattern? Scroller() => AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.IsScrollPatternAvailableProperty, true)).Cast<AutomationElement>()
            .Select(e => (ScrollPattern)e.GetCurrentPattern(ScrollPattern.Pattern)).FirstOrDefault(p => p.Current.VerticallyScrollable);

        double Scrolled() => Scroller()?.Current.VerticalScrollPercent ?? 0;

        void Scroll(double percent)
        {
            Scroller()?.SetScrollPercent(ScrollPattern.NoScroll, percent);
            Thread.Sleep(500);
        }

        (byte R, byte G, byte B) Middle()
        {
            var r = target.Windows().First(w => w.Handle == window).Rect;
            return Screen.Pixel(r.left + 12, r.bottom - 100); // 侧边栏空着的地方
        }

        JsonNode? Saved(string group, string name)
        {
            try { return JsonNode.Parse(File.ReadAllText(target.SettingsFile))?[group]?[name]; }
            catch (Exception e) when (e is IOException or System.Text.Json.JsonException) { return null; }
        }
    }

    private static (int X, int Y) Center(AutomationElement element)
    {
        var r = element.Current.BoundingRectangle;
        return ((int)(r.Left + r.Width / 2), (int)(r.Top + r.Height / 2));
    }
}
