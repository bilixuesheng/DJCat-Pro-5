using DJCat.Core.Home;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace DJCat.App.Shell;

/// <summary>
/// 一片可拖动排序的格子：按住 <see cref="MakeDraggable"/> 登记的把手就拖起来，邻居滑开让位，拖到边缘时所在的滚动区跟着滚。
/// 占哪个格子的规则见 <see cref="SortSlots"/>。
/// </summary>
public sealed partial class SortPanel : Panel
{
    private readonly List<UIElement> _items = [];
    private readonly HashSet<UIElement> _settled = [];
    private readonly Border _hole = new() { Style = (Style)Application.Current.Resources["SortHoleStyle"], Visibility = Visibility.Collapsed };
    private readonly ImplicitAnimationCollection _glide;
    private readonly Vector3KeyFrameAnimation _land; // 松手后落进格子
    private ScrollViewer? _scroller;
    private UIElement? _held; // 正拖着的
    private UIElement? _lifted; // 最后拖过的，松手后还在往格子里落，先不放回下面
    private uint _pointer;
    private Point _grab, _at; // 按在这一项的哪里；指针现在在滚动区的哪里
    private TimeSpan _ticked;
    private string _before = "";

    public SortPanel()
    {
        Children.Add(_hole);
        var compositor = CompositionTarget.GetCompositorForCurrentThread();
        var move = compositor.CreateVector3KeyFrameAnimation();
        var ease = compositor.CreateCubicBezierEasingFunction(new(0.215f, 0.61f), new(0.355f, 1));
        move.InsertExpressionKeyFrame(1, "this.FinalValue", ease);
        (move.Target, move.Duration) = ("Offset", TimeSpan.FromMilliseconds(180));
        _glide = compositor.CreateImplicitAnimationCollection();
        _glide["Offset"] = move;
        _land = compositor.CreateVector3KeyFrameAnimation();
        _land.InsertKeyFrame(1, default, ease);
        _land.Duration = move.Duration;
        Unloaded += (_, _) => Release();
    }

    /// <summary>每一格的宽；不设就是一行一格、占满宽度。</summary>
    public double ItemWidth { get; set; } = double.NaN;
    public double ItemHeight { get; set; }
    public double Gap { get; set; }

    /// <summary>按现在的顺序。</summary>
    public IReadOnlyList<UIElement> Items => _items;

    /// <summary>拖完放手，而且顺序变了。</summary>
    public event Action? Sorted;

    /// <summary>换成这些，按这个顺序；还在的留着不重建。</summary>
    public void SetItems(params UIElement[] items)
    {
        if (_items.SequenceEqual(items)) return;
        Release();
        foreach (var gone in _items.Except(items).ToList())
        {
            Children.Remove(gone);
            _settled.Remove(gone);
        }
        foreach (var added in items.Except(_items).ToList())
        {
            ElementCompositionPreview.SetIsTranslationEnabled(added, true);
            Children.Add(added);
        }
        _items.Clear();
        _items.AddRange(items);
        FollowOrder();
        InvalidateMeasure();
    }

    /// <summary>按住 <paramref name="handle"/> 就能拖动 <paramref name="item"/>。把手上的手指不再滚动页面。</summary>
    public void MakeDraggable(UIElement item, UIElement handle)
    {
        handle.ManipulationMode = ManipulationModes.None;
        handle.PointerPressed += (_, e) =>
        {
            if (_held is not null || !e.GetCurrentPoint(null).Properties.IsLeftButtonPressed || !_items.Contains(item) || !handle.CapturePointer(e.Pointer)) return;
            e.Handled = true;
            Lift(item, e);
        };
        handle.PointerMoved += (_, e) =>
        {
            if (_held != item || e.Pointer.PointerId != _pointer) return;
            _at = e.GetCurrentPoint(Frame).Position;
            Follow();
        };
        handle.PointerReleased += (_, e) =>
        {
            handle.ReleasePointerCapture(e.Pointer);
            Let(e);
        };
        handle.PointerCanceled += (_, e) => Let(e);
        handle.PointerCaptureLost += (_, e) => Let(e);

        void Let(PointerRoutedEventArgs e)
        {
            if (_held == item && e.Pointer.PointerId == _pointer) Release();
        }
    }

    private UIElement Frame => _scroller ?? (UIElement)this;

    private SortSlots Slots(double width) => new(width, _items.Count, double.IsNaN(ItemWidth) ? width : ItemWidth, ItemHeight, Gap);

    protected override Size MeasureOverride(Size available)
    {
        var slots = Slots(available.Width);
        foreach (var child in Children) child.Measure(new(slots.ItemWidth, ItemHeight));
        return new(available.Width, slots.Height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var slots = Slots(final.Width);
        for (var i = 0; i < _items.Count; i++)
        {
            var slot = slots[i];
            Rect place = new(slot.X, slot.Y, slot.Width, slot.Height);
            _items[i].Arrange(place);
            if (_items[i] == _held) _hole.Arrange(place);
        }
        if (_items.Exists(i => !_settled.Contains(i))) DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, Settle);
        return final;
    }

    /// <summary>第一次露面直接在自己的格子里，之后换位置才滑过去。</summary>
    private void Settle()
    {
        foreach (var item in _items) if (_settled.Add(item) && item != _held) ElementCompositionPreview.GetElementVisual(item).ImplicitAnimations = _glide;
    }

    private void Lift(UIElement item, PointerRoutedEventArgs e)
    {
        for (DependencyObject? parent = this; parent is not null && _scroller is null; parent = VisualTreeHelper.GetParent(parent)) _scroller = parent as ScrollViewer;
        if (_lifted is not null) Canvas.SetZIndex(_lifted, 0);
        _held = _lifted = item;
        _pointer = e.Pointer.PointerId;
        _grab = e.GetCurrentPoint(item).Position;
        _at = e.GetCurrentPoint(Frame).Position;
        _before = Order();
        _ticked = TimeSpan.Zero;
        Canvas.SetZIndex(item, 1);
        var visual = ElementCompositionPreview.GetElementVisual(item);
        visual.ImplicitAnimations = null; // 跟手的这一项换格子时不能再滑
        visual.StopAnimation("Translation");
        _hole.Visibility = Visibility.Visible;
        InvalidateArrange();
        CompositionTarget.Rendering += Tick;
        Follow();
    }

    /// <summary>让拖着的那一项停在指针下，并占住中心所在的格子。</summary>
    private void Follow()
    {
        if (_held is not { } item) return;
        var slots = Slots(ActualWidth);
        var at = Frame.TransformToVisual(this).TransformPoint(_at);
        double x = at.X - _grab.X, y = at.Y - _grab.Y;
        var index = _items.IndexOf(item);
        if (slots.IndexAt(x + slots.ItemWidth / 2, y + slots.ItemHeight / 2) is >= 0 and var target && target != index)
        {
            _items.RemoveAt(index);
            _items.Insert(index = target, item);
            InvalidateArrange();
        }
        ElementCompositionPreview.GetElementVisual(item).Properties.InsertVector3("Translation", new((float)(x - slots[index].X), (float)(y - slots[index].Y), 0));
    }

    /// <summary>指针停在滚动区上下边缘附近时滚动，越靠边越快。</summary>
    private void Tick(object? sender, object e)
    {
        if (_scroller is null || e is not RenderingEventArgs frame) return;
        var passed = _ticked == TimeSpan.Zero ? 0 : (frame.RenderingTime - _ticked).TotalMilliseconds;
        _ticked = frame.RenderingTime;
        double edge = Math.Clamp(_scroller.ActualHeight / 4, 28, 72), below = _scroller.ActualHeight - edge;
        var distance = _at.Y < edge ? _at.Y - edge : _at.Y > below ? _at.Y - below : 0;
        if (distance != 0) _scroller.ChangeView(null, _scroller.VerticalOffset + Math.Clamp(distance / 4, -18, 18) * passed / 16, null, true);
        Follow();
    }

    private void Release()
    {
        if (_held is not { } item) return;
        _held = null;
        CompositionTarget.Rendering -= Tick;
        _hole.Visibility = Visibility.Collapsed;
        var visual = ElementCompositionPreview.GetElementVisual(item);
        visual.StartAnimation("Translation", _land);
        visual.ImplicitAnimations = _glide;
        FollowOrder();
        if (Order() != _before) Sorted?.Invoke();
    }

    /// <summary>Tab 键和读屏软件走的是子控件的顺序。拖着的时候不能动它：控件一离开界面，指针就丢了。</summary>
    private void FollowOrder()
    {
        for (var i = 0; i < _items.Count; i++)
        {
            var now = Children.IndexOf(_items[i]);
            if (now != i + 1) Children.Move((uint)now, (uint)(i + 1)); // 第 0 个是空位
        }
    }

    private string Order() => string.Join(',', _items.Select(i => i.GetHashCode()));
}
