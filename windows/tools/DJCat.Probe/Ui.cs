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
        var chosen = Where();
        list.Collapse();
        Thread.Sleep(300);
        Console.WriteLine($"“{box}”选了“{item}”：{string.Join("；", tries)}；选好 {chosen}；收起 {Where()}");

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

    /// <summary>滚到整个露出来，和人一样用滚轮；它可能在上面，也可能在下面。</summary>
    public void Reveal(string name, ControlType? type = null)
    {
        type ??= ControlType.Button;
        Find(name, type);
        Settle(); // 刚打开的页面还没排好
        for (var i = 0; i < 5 && !IsShown(); i++) Thread.Sleep(200); // 慢的机器上还要再等等
        if (IsShown()) return;
        if (Scrollers().All(s => !Scrolling(s).Current.VerticallyScrollable) && !Find(name, type).Current.BoundingRectangle.IsEmpty)
        {
            Console.WriteLine($"没有能滚的地方，照点“{name}”，那里是 {string.Join(" 和 ", Hits())}；{Areas()}");
            return;
        }
        var (x, y) = Beside();
        for (var i = 0; i < 5; i++) Turn(10);
        for (var i = 0; i < 40; i++)
        {
            if (IsShown()) return;
            Turn(-1);
        }
        throw new ProbeFailed($"滚到底也没露出“{name}”，它在 {Find(name, type).Current.BoundingRectangle}，滚轮在 {x},{y}，那里是 {string.Join(" 和 ", Hits())}；{Areas()}");

        // 指针放在滚动区左边的空白上，免得转到控件的数。系统报告的滚动区有时不全，那就放在控件左边。
        (int X, int Y) Beside()
        {
            var at = Find(name, type).Current.BoundingRectangle;
            var place = View(at);
            if (place is { IsEmpty: false, Width: > 0 }) return ((int)place.Left + 6, (int)(place.Top + place.Height / 2));
            Console.WriteLine($"“{name}”在 {at}，没露全，却找不到装着它的滚动区：{Areas()}");
            var window = target.Windows().First(w => w.Handle == Window).Rect;
            return (at.IsEmpty ? (window.left + window.right) / 2 : (int)at.Left - 20, (window.top + window.bottom) / 2);
        }

        void Turn(int notches)
        {
            Input.Wheel(x, y, notches);
            Settle(); // 滚动带动画，途中的位置不算数
        }

        // 上下两边碰到的都是它，才算整个露出来：报告的位置里可能有被对话框的按钮盖住的一截。下拉框报告的位置比看得见的四周各大 4 像素，所以往里收。
        // 只碰到最外层的窗格时说明不了什么，拿位置和滚动区比。
        bool IsShown()
        {
            var hits = Hits();
            if (hits.All(h => h == name)) return true;
            var at = Find(name, type).Current.BoundingRectangle;
            return hits.All(h => h.StartsWith('?')) && View(at) is var view && at.Top >= view.Top - 4 && at.Bottom <= view.Bottom + 4;
        }

        System.Windows.Rect View(System.Windows.Rect at) => Scrollers().Where(s => Scrolling(s).Current.VerticallyScrollable).Select(s => s.Current.BoundingRectangle).LastOrDefault(r => at.IsEmpty || (r.Left <= at.Left && r.Right >= at.Right));

        // 离上下两边不远的两点碰到了什么；碰到它或它里面的东西都算它。
        string[] Hits()
        {
            var control = Find(name, type);
            var at = control.Current.BoundingRectangle;
            if (at.IsEmpty) return ["没有位置"];
            var inset = Math.Min(8, at.Height / 3);
            return [At(at.Top + inset), At(at.Bottom - inset)];

            string At(double height)
            {
                AutomationElement? hit;
                try { hit = AutomationElement.FromPoint(new(at.Left + at.Width / 2, height)); }
                catch (Exception e) when (e is ElementNotAvailableException or System.Runtime.InteropServices.COMException) { return e.Message; }
                var met = new List<string>();
                if (hit?.Current.ControlType is { } kind && (kind == ControlType.Pane || kind == ControlType.Window)) return $"?{hit.Current.ClassName}“{hit.Current.Name}”";
                for (var i = 0; i < 6 && hit is not null; i++, hit = TreeWalker.RawViewWalker.GetParent(hit))
                {
                    if (hit == control || (hit.Current.ControlType == type && hit.Current.BoundingRectangle == at)) return name;
                    met.Add($"{hit.Current.ClassName}“{hit.Current.Name}”");
                }
                return string.Join(" < ", met);
            }
        }
    }

    public double Scrolled() => Scroller()?.Current.VerticalScrollPercent ?? 0;

    public void Scroll(double percent)
    {
        Scroller()?.SetScrollPercent(ScrollPattern.NoScroll, percent);
        Thread.Sleep(500);
    }

    private IEnumerable<AutomationElement> Scrollers() =>
        AutomationElement.FromHandle(Window).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.IsScrollPatternAvailableProperty, true)).Cast<AutomationElement>();

    /// <summary>界面报告了哪些滚动区，各自能不能滚。</summary>
    private string Areas() => string.Join("；", Scrollers().Select(s => $"{s.Current.ClassName}“{s.Current.Name}”在 {s.Current.BoundingRectangle}，{(Scrolling(s).Current.VerticallyScrollable ? "能滚" : "不能滚")}，露出 {Scrolling(s).Current.VerticalViewSize:F0}%"));

    private ScrollPattern? Scroller() => Scrollers().Select(Scrolling).FirstOrDefault(p => p.Current.VerticallyScrollable);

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
