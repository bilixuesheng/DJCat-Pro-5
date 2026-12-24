using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Automation;

namespace DJCat.Probe;

/// <summary>主窗口的界面：按名字找到控件，用手指去点。</summary>
internal sealed class Ui(Target target, string shots, string prefix)
{
    public nint Window { get; private set; }

    /// <summary>启动程序，等主窗口出来。</summary>
    public void Start()
    {
        target.Start();
        Window = Target.Wait("主窗口", target.MainWindow, 30);
        Thread.Sleep(1200);
    }

    /// <summary>再运行一次程序，让藏着的主窗口出来。</summary>
    public void Reopen()
    {
        target.Launch().WaitForExit();
        Window = Target.Wait("主窗口", target.MainWindow, 30);
        Thread.Sleep(1200);
    }

    /// <summary>等程序自己退出又打开。</summary>
    public void Follow()
    {
        target.Follow();
        Window = Target.Wait("主窗口", target.MainWindow, 30);
        Thread.Sleep(1200);
    }

    public void Save(string name)
    {
        Thread.Sleep(500);
        Screen.Capture().Save(Path.Combine(shots, $"{prefix}-{name}.png"));
    }

    public AutomationElement Find(string name, ControlType? type = null) => Target.Find(Window, name, type);

    public bool Exists(string name) => AutomationElement.FromHandle(Window).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, name)) is not null;

    public void Tap(string name, ControlType? type = null)
    {
        Find(name, type); // 先等它出来再等画面停：刚打开的页面还在推移
        Settle();
        var (x, y) = Center(Find(name, type));
        // 展示窗口关掉时主窗口先露面，那一下它还在上面，点早了就点在它身上。
        for (var i = 0; i < 20 && !Desk.IsOf(Window, x, y); i++) Thread.Sleep(100);
        Touch.Tap(x, y);
    }

    /// <summary>等画面停下来：页面还在推移时，控件不在它报告的位置上。一直在动的（转圈、走秒）至多等一秒。</summary>
    private static void Settle()
    {
        Thread.Sleep(200);
        var (deadline, last) = (Environment.TickCount64 + 1000, Screen.Capture());
        while (Environment.TickCount64 < deadline)
        {
            Thread.Sleep(80);
            var now = Screen.Capture();
            if (now.Pixels.AsSpan().SequenceEqual(last.Pixels)) return;
            last = now;
        }
    }

    /// <summary>点一下标题栏，让它回到最前面。刚打开的程序会再抢一次，抢走了就再点。</summary>
    public void Bring()
    {
        var at = target.Windows().First(w => w.Handle == Window).Rect;
        Target.Wait("主窗口回到前面", () =>
        {
            Touch.Tap(at.left + 60, at.top + 20);
            Thread.Sleep(1000); // 隔得太近算双击，会最大化
            return Desk.Foreground() == Window;
        });
        Thread.Sleep(300);
    }

    public ToggleState Toggle(string name) => ((TogglePattern)Find(name, ControlType.Button).GetCurrentPattern(TogglePattern.Pattern)).Current.ToggleState;

    public void Type(string box, string text) => ((ValuePattern)Find(box, ControlType.Edit).GetCurrentPattern(ValuePattern.Pattern)).SetValue(text);

    public void Pick(string box, string item)
    {
        var combo = Find(box, ControlType.ComboBox);
        combo.SetFocus(); // 像人点它那样：不然收起来时焦点回到原来的输入框，页面跟着滚过去
        ((ExpandCollapsePattern)combo.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
        Thread.Sleep(300);
        // 没滚到的选项还没有建出来，要先请下拉框找到它。
        if (combo.TryGetCurrentPattern(ItemContainerPattern.Pattern, out var items)
            && ((ItemContainerPattern)items).FindItemByProperty(null, AutomationElement.NameProperty, item) is { } hidden
            && hidden.TryGetCurrentPattern(VirtualizedItemPattern.Pattern, out var made)) ((VirtualizedItemPattern)made).Realize();
        var option = Target.Wait($"选项“{item}”", () => combo.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, item))
            ?? AutomationElement.FromHandle(Window).FindFirst(TreeScope.Descendants, new AndCondition(new PropertyCondition(AutomationElement.NameProperty, item), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem))));
        ((SelectionItemPattern)option.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Thread.Sleep(300);
        ((ExpandCollapsePattern)combo.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Collapse();
        Thread.Sleep(300);
    }

    /// <summary>展开一张卡片，或者收起来。</summary>
    public void Expand(string name)
    {
        var card = Target.Wait($"能展开的“{name}”", () => AutomationElement.FromHandle(Window).FindFirst(TreeScope.Descendants, new AndCondition(new PropertyCondition(AutomationElement.NameProperty, name), new PropertyCondition(AutomationElement.IsExpandCollapsePatternAvailableProperty, true))));
        var pattern = (ExpandCollapsePattern)card.GetCurrentPattern(ExpandCollapsePattern.Pattern);
        if (pattern.Current.ExpandCollapseState == ExpandCollapseState.Collapsed) pattern.Expand();
        else pattern.Collapse();
        Thread.Sleep(600);
    }

    public bool CanScroll => Scroller() is not null;

    /// <summary>滚到按钮露出来；它可能在上面，也可能在下面。</summary>
    public void Reveal(string name)
    {
        for (var percent = 0; !Visible() && percent <= 100; percent += 25) Scroll(percent);

        bool Visible() // 整个滚出去的，报告的位置是空的
        {
            var button = Find(name, ControlType.Button);
            return !button.Current.IsOffscreen && Center(button).Y <= target.Windows().First(w => w.Handle == Window).Rect.bottom - 40;
        }
    }

    public double Scrolled() => Scroller()?.Current.VerticalScrollPercent ?? 0;

    public void Scroll(double percent)
    {
        Scroller()?.SetScrollPercent(ScrollPattern.NoScroll, percent);
        Thread.Sleep(500);
    }

    private ScrollPattern? Scroller() => AutomationElement.FromHandle(Window).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.IsScrollPatternAvailableProperty, true)).Cast<AutomationElement>()
        .Select(e => (ScrollPattern)e.GetCurrentPattern(ScrollPattern.Pattern)).FirstOrDefault(p => p.Current.VerticallyScrollable);

    /// <summary>已经存进设置文件的值。</summary>
    public JsonNode? Saved(string group, string name)
    {
        try { return JsonNode.Parse(File.ReadAllText(target.SettingsFile))?[group]?[name]; }
        catch (Exception e) when (e is IOException or JsonException) { return null; }
    }

    /// <summary>窗口里全部按钮的名字。</summary>
    public static List<string> Buttons(nint window) => [.. AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)).Cast<AutomationElement>().Select(b => b.Current.Name)];

    public static (int X, int Y) Center(AutomationElement element)
    {
        var r = element.Current.BoundingRectangle;
        return ((int)(r.Left + r.Width / 2), (int)(r.Top + r.Height / 2));
    }
}
