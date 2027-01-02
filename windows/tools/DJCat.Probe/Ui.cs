using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Automation;
using Windows.Win32.UI.Input.KeyboardAndMouse;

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
    public static bool IsTyping => Focus(f => f.Current.ControlType) == ControlType.Edit;

    /// <summary>键盘焦点在谁身上。</summary>
    public static string? Focused => Focus(f => f.Current.Name);

    /// <summary>下拉框正收起来、窗口正关掉时，问到的那一个可能刚好没了，等它落到下一个身上再问。</summary>
    private static T? Focus<T>(Func<AutomationElement, T> ask) where T : class
    {
        for (var i = 0; ; i++)
        {
            try { return AutomationElement.FocusedElement is { } focused ? ask(focused) : null; }
            catch (ElementNotAvailableException) when (i < 20) { Thread.Sleep(100); }
        }
    }

    /// <summary>窗口里看得见以这几个字开头的一段文字。</summary>
    public bool Says(string start) => AutomationElement.FromHandle(Window).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)).Cast<AutomationElement>().Any(t => t.Current.Name.StartsWith(start));

    public bool Exists(string name) => AutomationElement.FromHandle(Window).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, name)) is not null;

    /// <summary>侧边栏的这一项上有表示有更新的点。</summary>
    public bool IsMarked(string name) => Find(name, ControlType.RadioButton).Current.ItemStatus == "有更新";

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

    /// <summary>滚到露出来再点：进设置的下一级、从主页打开一张卡片。</summary>
    public void Go(string button)
    {
        Reveal(button);
        Tap(button, ControlType.Button);
    }

    public ToggleState Toggle(string name) => Switch(name).Current.ToggleState;

    /// <summary>拨一下开关。</summary>
    public void Flip(string name) => Switch(name).Toggle();

    /// <summary>按名字找开关；面包屑可能和它同名，也算按钮。</summary>
    private TogglePattern Switch(string name) => (TogglePattern)Target.Wait($"开关“{name}”", () => AutomationElement.FromHandle(Window).FindFirst(TreeScope.Descendants, new AndCondition(new PropertyCondition(AutomationElement.NameProperty, name), new PropertyCondition(AutomationElement.IsTogglePatternAvailableProperty, true)))).GetCurrentPattern(TogglePattern.Pattern);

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
        var chosen = Where();
        list.Collapse();
        Thread.Sleep(300);
        Console.WriteLine($"“{box}”选了“{item}”：{string.Join("；", tries)}；选好 {chosen}；收起 {Where()}");

        string Where() => $"在 {Find(box, ControlType.ComboBox).Current.BoundingRectangle}，滚到 {Scrolled():F1}%，焦点在“{Focused}”";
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

    /// <summary>
    /// 滚到整个露出来，和用键盘的人一样：焦点交给它，按 Tab 离开再退回来，WinUI 会把它滚进来。
    /// 不靠位置判断露没露全：系统报告的滚动区有时是整块内容那么大，按坐标又只问得到窗口。
    /// </summary>
    public void Reveal(string name, ControlType? type = null)
    {
        type ??= ControlType.Button;
        Find(name, type);
        Settle(); // 刚打开的页面还没排好
        Find(name, type).SetFocus();
        Input.Key(VIRTUAL_KEY.VK_TAB);
        Thread.Sleep(100);
        Input.Key(VIRTUAL_KEY.VK_TAB, VIRTUAL_KEY.VK_SHIFT);
        Settle(); // 滚动带动画
        var focus = AutomationElement.FocusedElement?.Current;
        var at = Find(name, type).Current;
        if (focus?.Name != name || at.IsOffscreen) throw new ProbeFailed($"没能露出“{name}”，它在 {at.BoundingRectangle}，焦点在“{focus?.Name}”");
    }

    public double Scrolled() => Scroller() is { } scroller ? Pattern(scroller).Current.VerticalScrollPercent : 0;

    /// <summary>
    /// 用 UI 自动化滚。它替人操作之前总先把焦点放到里面的第一个控件上（IUIAutomation2.AutoSetFocus），那个控件不在眼前时页面会滚回去露出它，
    /// 所以再滚一次。要看人滚的时候页面怎么样，用 <see cref="Wheel"/>。
    /// </summary>
    public void Scroll(double percent)
    {
        for (var i = 0; i < 2 && Scroller() is { } scroller; i++)
        {
            Pattern(scroller).SetScrollPercent(ScrollPattern.NoScroll, percent);
            Thread.Sleep(500);
        }
    }

    /// <summary>鼠标放在左边（那里没有会吃掉滚轮的控件），用滚轮滚到底。</summary>
    public void Wheel()
    {
        if (Scroller() is not { } scroller) throw new ProbeFailed("没有能滚的地方");
        var area = scroller.Current.BoundingRectangle;
        Input.Move((int)area.Left + 30, (int)(area.Top + area.Height / 2));
        Input.Nudge();
        for (var i = 0; i < 20; i++)
        {
            Input.Wheel();
            Thread.Sleep(50);
        }
        Settle();
    }

    private AutomationElement? Scroller() =>
        AutomationElement.FromHandle(Window).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.IsScrollPatternAvailableProperty, true)).Cast<AutomationElement>()
            .FirstOrDefault(s => Pattern(s).Current.VerticallyScrollable);

    private static ScrollPattern Pattern(AutomationElement scroller) => (ScrollPattern)scroller.GetCurrentPattern(ScrollPattern.Pattern);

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
