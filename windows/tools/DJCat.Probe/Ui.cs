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
        Opened();
    }

    /// <summary>再运行一次程序，让藏着的主窗口出来。</summary>
    public void Reopen()
    {
        target.Launch().WaitForExit();
        Opened();
    }

    /// <summary>等程序自己退出又打开。</summary>
    public void Follow()
    {
        target.Follow();
        Opened();
    }

    private void Opened()
    {
        Window = Target.Wait("主窗口", target.MainWindow, 30);
        Thread.Sleep(300);
        Target.Wait("启动屏收起", () => !Exists("正在打开电教猫"));
        Thread.Sleep(1200);
    }

    public void Save(string name)
    {
        Thread.Sleep(500);
        Screen.Capture().Save(Path.Combine(shots, $"{prefix}-{name}.png"));
    }

    public AutomationElement Find(string name, ControlType? type = null) => Target.Find(Window, name, type);

    /// <summary>键盘焦点在一个输入框里。</summary>
    public static bool IsTyping => AutomationElement.FocusedElement?.Current.ControlType == ControlType.Edit;

    /// <summary>窗口里看得见以这几个字开头的一段文字。</summary>
    public bool Says(string start) => AutomationElement.FromHandle(Window).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)).Cast<AutomationElement>().Any(t => t.Current.Name.StartsWith(start));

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
        // 像人那样滚过去点开：直接叫它展开的话，焦点还在原来的输入框，收起来时页面跟着滚回那里。
        Reveal(box, ControlType.ComboBox);
        var combo = Find(box, ControlType.ComboBox);
        var list = (ExpandCollapsePattern)combo.GetCurrentPattern(ExpandCollapsePattern.Pattern);
        var tries = new List<string>();
        for (var i = 0; list.Current.ExpandCollapseState != ExpandCollapseState.Expanded; i++)
        {
            if (i == 3) throw new ProbeFailed($"“{box}”点不开：{string.Join("；", tries)}");
            var before = Where();
            Tap(box, ControlType.ComboBox);
            Thread.Sleep(500);
            tries.Add($"{before} → {Where()}");
        }
        // 没滚到的选项还没有建出来，要先请下拉框找到它。
        if (combo.TryGetCurrentPattern(ItemContainerPattern.Pattern, out var items)
            && ((ItemContainerPattern)items).FindItemByProperty(null, AutomationElement.NameProperty, item) is { } hidden
            && hidden.TryGetCurrentPattern(VirtualizedItemPattern.Pattern, out var made)) ((VirtualizedItemPattern)made).Realize();
        var option = Target.Wait($"选项“{item}”", () => combo.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, item))
            ?? AutomationElement.FromHandle(Window).FindFirst(TreeScope.Descendants, new AndCondition(new PropertyCondition(AutomationElement.NameProperty, item), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem))));
        ((SelectionItemPattern)option.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Thread.Sleep(300);
        list.Collapse();
        Thread.Sleep(300);

        string Where() => $"在 {Find(box, ControlType.ComboBox).Current.BoundingRectangle}，滚到 {Scrolled():F1}%，焦点在“{AutomationElement.FocusedElement?.Current.Name}”";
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

    /// <summary>滚到整个露出来；它可能在上面，也可能在下面。不在能滚的地方里就不用滚。</summary>
    public void Reveal(string name, ControlType? type = null)
    {
        type ??= ControlType.Button;
        Find(name, type);
        Settle(); // 刚打开的页面还没排好，这时还看不出它能滚
        var place = Scrollable();
        for (var i = 0; i < 10 && place is null && IsCut(); i++) // 慢的机器上还要再等等
        {
            Thread.Sleep(200);
            place = Scrollable();
        }
        if (place is null || IsWhole()) return;
        // 用滚轮，和人一样；指针放在左边的空白上，免得转到控件的数。
        var box = place.Current.BoundingRectangle;
        var (x, y) = ((int)box.Left + 6, (int)(box.Top + box.Height / 2));
        while (Scrolling(place).Current.VerticalScrollPercent > 0.5) Turn(10);
        while (!IsWhole() && Scrolling(place).Current.VerticalScrollPercent < 99.5) Turn(-1);

        void Turn(int notches)
        {
            var from = Scrolling(place).Current.VerticalScrollPercent;
            Input.Wheel(x, y, notches);
            Settle(); // 滚动带动画，途中报告的位置不算数
            if (Scrolling(place).Current.VerticalScrollPercent == from) throw new ProbeFailed($"找“{name}”时滚不动，停在 {from:F1}%");
        }

        bool IsWhole() // 报告的位置只是看得见的那一块：碰到边就是被切掉了，整个滚出去的是空的
        {
            var (at, view) = (Find(name, type).Current.BoundingRectangle, place.Current.BoundingRectangle);
            return !at.IsEmpty && at.Top > view.Top + 2 && at.Bottom < view.Bottom - 2; // 差一两个像素是取整来的，不是没被切
        }

        // 从外往里找，留最里面那层；顺着父级往上找的话，中间断了就找不到。
        AutomationElement? Scrollable()
        {
            var inside = new AndCondition(new OrCondition(new PropertyCondition(AutomationElement.NameProperty, name), new PropertyCondition(AutomationElement.AutomationIdProperty, name)), new PropertyCondition(AutomationElement.ControlTypeProperty, type));
            return AutomationElement.FromHandle(Window).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.IsScrollPatternAvailableProperty, true)).Cast<AutomationElement>()
                .LastOrDefault(s => Scrolling(s).Current.VerticallyScrollable && s.FindFirst(TreeScope.Descendants, inside) is not null);
        }

        bool IsCut() => Find(name, type).Current.BoundingRectangle is var at && (at.IsEmpty || at.Bottom > target.Windows().First(w => w.Handle == Window).Rect.bottom - 14); // 窗口的矩形里有看不见的边
    }

    public double Scrolled() => Scroller()?.Current.VerticalScrollPercent ?? 0;

    public void Scroll(double percent)
    {
        Scroller()?.SetScrollPercent(ScrollPattern.NoScroll, percent);
        Thread.Sleep(500);
    }

    private ScrollPattern? Scroller() => AutomationElement.FromHandle(Window).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.IsScrollPatternAvailableProperty, true)).Cast<AutomationElement>().Select(Scrolling).FirstOrDefault(p => p.Current.VerticallyScrollable);

    private static ScrollPattern Scrolling(AutomationElement scroller) => (ScrollPattern)scroller.GetCurrentPattern(ScrollPattern.Pattern);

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
