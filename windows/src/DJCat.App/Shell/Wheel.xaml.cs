using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace DJCat.App.Shell;

/// <summary>
/// 时间选择器里的一列数字，首尾相接，停在正中的就是选中的。系统自己的那一列（LoopingSelector）不许别的程序用，
/// 所以用滚动控件加对齐点拼：手指甩动、减速和停在整格上都由系统的滚动完成。
/// </summary>
public sealed partial class Wheel : UserControl
{
    private const double RowHeight = 40;
    private const int Copies = 100, Page = 8; // 同一组数字接着排一百遍，从正中开始，甩不到头

    private int _count, _start, _wheel;
    private int? _target; // 正滚过去的那一格
    private int _move;
    private bool _placed;

    public Wheel() => InitializeComponent();

    internal void Fill(string unit, int count, int value)
    {
        (_count, _start) = (count, Copies / 2 * count + value);
        AutomationProperties.SetName(this, unit);
        var texts = Enumerable.Range(0, count).Select(n => $"{n}{unit}").ToArray();
        Items.ItemsSource = Enumerable.Repeat(texts, Copies).SelectMany(t => t).ToList();
    }

    /// <summary>正中的那个数；还在滚就是要停到的那个。</summary>
    internal int Value => Index % _count;

    private int Index => _placed ? _target ?? (int)((Scroller.VerticalOffset + Scroller.ViewportHeight / 2) / RowHeight) : _start;

    private double OffsetOf(int index) => (index + 0.5) * RowHeight - Scroller.ViewportHeight / 2;

    private void MoveTo(int index)
    {
        if (!_placed) return;
        _target = Math.Clamp(index, Page, Copies * _count - Page);
        _move = Scroller.ScrollTo(0, OffsetOf(_target.Value), new ScrollingScrollOptions(ScrollingAnimationMode.Auto, ScrollingSnapPointsMode.Ignore));
    }

    /// <summary>滚到最近的一个 <paramref name="value"/>。</summary>
    private void Pick(int value)
    {
        var step = ((value - Value) % _count + _count) % _count;
        MoveTo(Index + (step > _count / 2 ? step - _count : step));
    }

    // ---- 第一次排好版：装上对齐点，停在开始的数上 ----

    private void OnLaidOut(ScrollView sender, object args) => Place();

    private void OnResized(object sender, SizeChangedEventArgs e) => Place();

    private void Place()
    {
        if (_placed || Scroller.ScrollPresenter is not { } presenter || Scroller.ViewportHeight == 0 || Scroller.ExtentHeight < OffsetOf(_start) + Scroller.ViewportHeight) return;
        presenter.VerticalSnapPoints.Add(new RepeatedScrollSnapPoint(RowHeight / 2, RowHeight, 0, Copies * _count * RowHeight, ScrollSnapPointsAlignment.Center));
        _placed = true;
        _target = _start;
        _move = Scroller.ScrollTo(0, OffsetOf(_start), new ScrollingScrollOptions(ScrollingAnimationMode.Disabled, ScrollingSnapPointsMode.Ignore));
    }

    private void OnScrolled(ScrollView sender, ScrollingScrollCompletedEventArgs args)
    {
        if (args.CorrelationId == _move) _target = null;
    }

    private void OnStateChanged(ScrollView sender, object args)
    {
        if (sender.State == ScrollingInteractionState.Interaction) _target = null; // 手指按住了，停在哪由手指定
    }

    // ---- 点按、滚轮、键盘 ----

    private void OnItem(object sender, RoutedEventArgs e) => MoveTo(Items.GetElementIndex((UIElement)sender));
    private void OnUp(object sender, RoutedEventArgs e) => MoveTo(Index - 1);
    private void OnDown(object sender, RoutedEventArgs e) => MoveTo(Index + 1);

    protected override void OnPointerWheelChanged(PointerRoutedEventArgs e)
    {
        e.Handled = true;
        _wheel += e.GetCurrentPoint(this).Properties.MouseWheelDelta;
        var rows = _wheel / 120;
        if (rows == 0) return;
        _wheel -= rows * 120;
        MoveTo(Index - rows);
    }

    protected override void OnPointerEntered(PointerRoutedEventArgs e) => ShowArrows(e.Pointer.PointerDeviceType == PointerDeviceType.Mouse);
    protected override void OnPointerExited(PointerRoutedEventArgs e) => ShowArrows(false);

    private void ShowArrows(bool shown) => UpButton.Visibility = DownButton.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;

    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        e.Handled = true;
        switch (e.Key)
        {
            case VirtualKey.Up: MoveTo(Index - 1); break;
            case VirtualKey.Down: MoveTo(Index + 1); break;
            case VirtualKey.PageUp: MoveTo(Index - Page); break;
            case VirtualKey.PageDown: MoveTo(Index + Page); break;
            case VirtualKey.Home: Pick(0); break;
            case VirtualKey.End: Pick(_count - 1); break;
            default: e.Handled = false; break;
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>读屏软件把一列当成一个可以加减的数，不念那几千格。</summary>
    private sealed partial class Peer(Wheel owner) : FrameworkElementAutomationPeer(owner), IRangeValueProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Spinner;
        protected override IList<AutomationPeer> GetChildrenCore() => [];
        protected override object GetPatternCore(PatternInterface pattern) => pattern == PatternInterface.RangeValue ? this : base.GetPatternCore(pattern);

        public bool IsReadOnly => false;
        public double Minimum => 0;
        public double Maximum => owner._count - 1;
        public double SmallChange => 1;
        public double LargeChange => Page;
        public double Value => owner.Value;
        public void SetValue(double value) => owner.Pick((int)Math.Clamp(value, Minimum, Maximum));
    }
}
