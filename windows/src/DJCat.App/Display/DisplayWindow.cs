using System.Diagnostics;
using DJCat.App.Shell;
using DJCat.Core.Diagnostics;
using DJCat.Core.Display;
using DJCat.Core.Home;
using DJCat.Core.Settings;
using DJCat.Core.Theming;
using DJCat.Platform;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using WinRT.Interop;

namespace DJCat.App.Display;

/// <summary>
/// Display Window：投送、考试倒计时和全屏时钟共用。窗口一直占满屏幕、背景透明，全屏、窗口化和 Floating Button 都是同一张卡片的三种样子，
/// 切换、拖动和缩放都只动卡片。理由见 docs/adr/0019。
/// </summary>
public abstract partial class DisplayWindow : Window
{
    protected enum Look { Full, Windowed, Button }

    private const double IdleOpacity = 0.5, DragThreshold = 4;

    private readonly DisplaySettings _display;
    private readonly PersonalizationSettings _personalization;
    private readonly StageWindow _stage;
    private readonly Bindings _bindings = new();
    private readonly Backdrop _backdrop = new();
    private readonly UserControl _root = new();
    private readonly Grid _mover = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top }, _clipper = new();
    private readonly Morph _morph;

    private Look _look, _beforeButton;
    private Box _box, _boxBeforeButton;
    private FrameworkElement? _face;
    private bool _busy, _hovered, _started, _stale;
    private Drag? _drag;
    private Flyout? _confirm;

    private sealed record Drag(uint Pointer, Edges Edges, double X, double Y, Box Box) { public bool Moved; }

    protected DisplayWindow(string title, DisplaySettings display, PersonalizationSettings personalization, Theme theme)
    {
        (_display, _personalization, Title) = (display, personalization, title);
        SystemBackdrop = new Transparent();
        AppWindow.IsShownInSwitchers = false;
        if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.SetBorderAndTitleBar(false, false);
        _stage = new StageWindow(WindowNative.GetWindowHandle(this));
        _stage.ScreenChanged += OnScreenChanged;

        var shadow = new Canvas();
        _mover.Children.Add(shadow);
        _mover.Children.Add(_clipper);
        _root.Content = _mover;
        Content = _root;
        theme.Follow(_root);
        _morph = new Morph(_mover, shadow, _clipper);

        _mover.PointerPressed += OnPressed;
        _mover.PointerMoved += OnMoved;
        _mover.PointerReleased += OnReleased;
        _mover.PointerCaptureLost += (_, _) => EndDrag();
        _mover.PointerEntered += (_, _) => Hover(true);
        _mover.PointerExited += (_, _) => Hover(false);
        Closed += (_, _) =>
        {
            _bindings.Dispose();
            _stage.Dispose();
            Memory.LetGo(this);
        };

        _bindings.Watch(display.BackgroundMode, _ => Restyle());
        _bindings.Watch(display.BackgroundColor, _ => Restyle());
        _bindings.Watch(display.BackgroundImagePath, _ => Restyle());
        _bindings.Watch(display.BackgroundScale, _ => Restyle());
        _bindings.Watch(display.ActionButtonPosition, _ => Restyle());
        _bindings.Watch(personalization.ThemeColorPreset, _ => Restyle());
        _bindings.Watch(personalization.CustomThemeColor, _ => Restyle());
        theme.FontChanged += Restyle;
        _bindings.OnDispose(() => theme.FontChanged -= Restyle);
    }

    /// <summary>用户点了关闭并确认过。窗口随后关掉。</summary>
    public event Action? Dismissed;

    /// <summary>正文。每次切换都新建一份，<paramref name="previous"/> 是切换前那份，用来接着原来的样子（如滚动位置）。</summary>
    protected abstract FrameworkElement CreateBody(bool windowed, FrameworkElement? previous);

    /// <summary>没选背景时一律黑底，否则跟随深浅主题。</summary>
    protected abstract bool AlwaysBlack { get; }

    /// <summary>关闭前问的那句话下面的说明。</summary>
    protected abstract string CloseWarning { get; }

    /// <summary>窗口化时能不能拖边缩放。</summary>
    protected virtual bool CanResize => false;

    /// <summary>窗口化和关闭之外，排在最前面的 Corner Button。</summary>
    protected virtual void AddButtons(DisplayFace face) { }

    protected FrameworkElement? CurrentBody { get; private set; }

    public void Start(bool windowed = false)
    {
        var look = windowed ? Look.Windowed : Look.Full;
        _box = BoxOf(look);
        Place(look, CreateFace(look, _box));
        _stage.Show(activate: true);
        _started = true;
    }

    // ---- 三种样子 ----

    private Box BoxOf(Look look) => Snap(look switch
    {
        Look.Full => _display.ShowTaskbar.Value ? _stage.Work : _stage.Screen,
        Look.Windowed => InitialWindowedBox(_stage.Work),
        _ => CardLayout.FloatingButton(_stage.Work, _display.ActionButtonPosition.Value == ButtonCorner.Left),
    });

    protected virtual Box InitialWindowedBox(Box work) => CardLayout.Windowed(work);

    /// <summary>对齐到物理像素，否则文字发虚。</summary>
    private Box Snap(Box b)
    {
        double left = Round(b.X), top = Round(b.Y);
        return new(left, top, Round(b.Right) - left, Round(b.Bottom) - top);

        double Round(double v) => Math.Round(v * _stage.Scale) / _stage.Scale;
    }

    private CardShape Shape(Look look, Box box) => look switch
    {
        Look.Full => new(box, 0, 0, 1),
        Look.Windowed => new(box, CardLayout.CornerRadius, 1, 1),
        _ => new(box, CardLayout.ButtonSize / 2, 0, _hovered || _drag is not null ? 1 : IdleOpacity),
    };

    private FrameworkElement CreateFace(Look look, Box box)
    {
        var colors = CloseButtonColors.From(_personalization.ThemeColor);
        if (look == Look.Button) return new FloatingButtonFace(colors);
        var windowed = look == Look.Windowed;
        CurrentBody = CreateBody(windowed, CurrentBody);
        var face = new DisplayFace(windowed, CurrentBody, _display, _backdrop, AlwaysBlack) { Width = box.Width, Height = box.Height };
        AddButtons(face);
        if (windowed) face.AddButton("FULL_SCREEN", "全屏", () => Change(Look.Full, BoxOf(Look.Full)));
        else face.AddButton("COPY", "窗口化", () => Change(Look.Windowed, BoxOf(Look.Windowed)));
        Button close = null!;
        close = face.AddButton("CLOSE", "关闭", () => ConfirmClose(close), colors);
        return face;
    }

    /// <summary>收成 Floating Button，点它恢复原来的样子。</summary>
    protected void Collapse()
    {
        (_beforeButton, _boxBeforeButton) = (_look, _box);
        Change(Look.Button, BoxOf(Look.Button));
    }

    private void Restore() => Change(_beforeButton, _beforeButton == Look.Full ? BoxOf(Look.Full) : _boxBeforeButton);

    /// <summary>换一种样子，带过渡动画。</summary>
    private async void Change(Look look, Box box)
    {
        if (_busy) return;
        _busy = true;
        var clock = Stopwatch.StartNew();
        try
        {
            var (from, old) = (Shape(_look, _box), _face!);
            _hovered = false;
            var to = Shape(look, box);
            var face = CreateFace(look, box);
            if (!_personalization.WindowTransition.Value)
            {
                (_look, _box) = (look, box);
                Place(look, face);
                return;
            }

            _root.IsHitTestVisible = false;
            face.Opacity = 1 / 256.0; // 看不出来，但不是 0：完全透明的 WinUI 不画，会攒到动画第一帧才画
            _clipper.Children.Add(face);
            _clipper.UpdateLayout();
            _stage.Clip(null);
            _stage.CoversTaskbar = false; // 窗口差一个像素也是改大小，要在动画之前改完
            _stage.Topmost = true; // 动画途中不让别的窗口插到上面
            for (var i = 0; i < 3; i++) await NextFrame(); // 新的一面先画好、显示过，动画第一帧才不卡
            var prepared = clock.ElapsedMilliseconds;
            var ended = new TaskCompletionSource();
            _morph.Start(from, new(old, old.ActualWidth, old.ActualHeight, old is DisplayFace), to, new(face, box.Width, box.Height, face is DisplayFace),
                TimeSpan.FromMilliseconds(look == Look.Button ? 350 : 250), slowAtBothEnds: look == Look.Button, ended.SetResult);
            await ended.Task;
            (_look, _box) = (look, box);
            Place(look, face);
            Log.Info($"窗口过渡：准备 {prepared} ms，走完 {clock.ElapsedMilliseconds} ms");
        }
        finally
        {
            _root.IsHitTestVisible = true;
            _busy = false;
            if (_stale) Restyle();
        }
    }

    /// <summary>开着的时候改了背景、颜色或按钮位置：照新的设置重建这张面。</summary>
    private void Restyle()
    {
        if (!_started) return;
        _stale = _busy; // 过渡途中不换，走完再说
        if (!_busy) Place(_look, CreateFace(_look, _box));
    }

    /// <summary>停在这种样子上：只剩这一张面，窗口按卡片的形状裁。</summary>
    private void Place(Look look, FrameworkElement face)
    {
        (_look, _face) = (look, face);
        if (!_clipper.Children.Contains(face)) _clipper.Children.Add(face);
        for (var i = _clipper.Children.Count - 1; i >= 0; i--)
            if (_clipper.Children[i] != face) _clipper.Children.RemoveAt(i);
        _morph.Rest(Shape(look, _box), round: look == Look.Button);
        face.Opacity = 1;
        _stage.CoversTaskbar = look == Look.Full && !_display.ShowTaskbar.Value;
        _stage.Topmost = look switch { Look.Full => _display.TopmostInFullscreen.Value, Look.Windowed => _display.TopmostInWindowed.Value, _ => true };
        ClipToCard();
    }

    private void ClipToCard()
    {
        if (_look == Look.Button) _stage.Clip(_box, StageShape.Ellipse);
        else _stage.Clip(_look == Look.Windowed ? _box.Inflated(24) : _box);
    }

    private static Task NextFrame()
    {
        var done = new TaskCompletionSource();
        void Tick(object? sender, object e)
        {
            CompositionTarget.Rendering -= Tick;
            done.SetResult();
        }
        CompositionTarget.Rendering += Tick;
        return done.Task;
    }

    private void OnScreenChanged()
    {
        if (!_started || _busy) return;
        _box = Snap(_look == Look.Full ? BoxOf(Look.Full) : CardLayout.KeptReachable(_box, _stage.Screen));
        ResizeFace();
        Place(_look, _face!);
    }

    private void ResizeFace()
    {
        if (_look != Look.Button) (_face!.Width, _face.Height) = (_box.Width, _box.Height);
    }

    // ---- 拖动、缩放和悬浮按钮的点击 ----

    private Edges EdgesAt(double x, double y) => CanResize && _look == Look.Windowed ? CardLayout.EdgesAt(_box, x, y) : Edges.None;

    private void Hover(bool over)
    {
        _hovered = over;
        if (_look == Look.Button && !_busy && _drag is null) _morph.Rest(Shape(_look, _box), round: true);
    }

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_busy || _drag is not null || _look == Look.Full || !e.GetCurrentPoint(_root).Properties.IsLeftButtonPressed) return;
        var at = e.GetCurrentPoint(_root).Position;
        if (!_mover.CapturePointer(e.Pointer)) return;
        _drag = new(e.Pointer.PointerId, EdgesAt(at.X, at.Y), at.X, at.Y, _box);
        if (_face is FloatingButtonFace button)
        {
            button.Pressed = true;
            _morph.Rest(Shape(_look, _box), round: true);
        }
        e.Handled = true;
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        var at = e.GetCurrentPoint(_root).Position;
        if (_drag is not { } drag)
        {
            if (_look == Look.Windowed && !_busy) ((DisplayFace)_face!).Cursor = EdgesAt(at.X, at.Y);
            return;
        }
        if (e.Pointer.PointerId != drag.Pointer) return;
        var (dx, dy) = (at.X - drag.X, at.Y - drag.Y);
        if (!drag.Moved)
        {
            if (Math.Abs(dx) + Math.Abs(dy) < DragThreshold) return;
            drag.Moved = true;
            _stage.Clip(null);
            if (_face is FloatingButtonFace button) button.Pressed = false;
        }
        if (drag.Edges != Edges.None)
        {
            _box = Snap(CardLayout.Resized(drag.Box, drag.Edges, dx, dy));
            ResizeFace();
        }
        else
        {
            if (_stage.FollowTo(StageWindow.Pointer)) // 拖到了另一块屏幕：舞台跟过去，仍抓着卡片的同一处
            {
                var (x, y) = _stage.FromScreen(StageWindow.Pointer);
                _drag = drag = new(drag.Pointer, drag.Edges, x, y, drag.Box.MovedTo(x - (drag.X - drag.Box.X), y - (drag.Y - drag.Box.Y))) { Moved = true };
                (dx, dy) = (0, 0);
            }
            _box = Snap(drag.Box.MovedTo(drag.Box.X + dx, drag.Box.Y + dy));
        }
        _morph.Rest(Shape(_look, _box), round: _look == Look.Button);
        e.Handled = true;
    }

    private void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_drag is not { } drag || e.Pointer.PointerId != drag.Pointer) return;
        var click = _look == Look.Button && !drag.Moved;
        _mover.ReleasePointerCapture(e.Pointer); // 引发 PointerCaptureLost，在那里收尾
        EndDrag();
        e.Handled = true;
        if (click) Restore();
    }

    private void EndDrag()
    {
        if (_drag is not { } drag) return;
        _drag = null;
        if (_face is FloatingButtonFace button) button.Pressed = false;
        if (drag.Moved) _box = Snap(CardLayout.KeptReachable(_box, _stage.Screen));
        _morph.Rest(Shape(_look, _box), round: _look == Look.Button);
        if (drag.Moved) ClipToCard();
    }

    // ---- 关闭 ----

    private void ConfirmClose(FrameworkElement button)
    {
        if (_display.ConfirmBeforeClose.Value) Confirm(button, "确认关闭？", CloseWarning, "关闭", Dismiss);
        else Dismiss();
    }

    /// <summary>在按钮旁边再问一句，点了 <paramref name="yes"/> 才做；点「取消」或别处都不做。</summary>
    protected void Confirm(FrameworkElement button, string title, string text, string yes, Action act)
    {
        if (_confirm is { IsOpen: true }) return;
        var no = new Button { Content = "取消", MinWidth = 80 };
        no.Click += (_, _) => _confirm!.Hide();
        var ok = new Button { Content = yes, Style = (Style)Application.Current.Resources["AccentButtonStyle"], MinWidth = 80 };
        ok.Click += (_, _) =>
        {
            _confirm!.Hide();
            act();
        };
        _confirm = new Flyout
        {
            // 弹在窗口外面也要能看见：窗口按卡片裁过。
            ShouldConstrainToRootBounds = false,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 12,
                Children =
                {
                    new FontIcon { Glyph = IconLibrary.Glyph("QUESTION"), FontSize = 18, Style = (Style)Application.Current.Resources["LibraryIconStyle"], VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 1, 0, 0) },
                    new StackPanel
                    {
                        Spacing = 12, MaxWidth = 320,
                        Children =
                        {
                            new TextBlock { Text = title, Style = (Style)Application.Current.Resources["BodyStrongTextStyle"] },
                            new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
                            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { no, ok } },
                        },
                    },
                },
            },
        };
        _confirm.ShowAt(button);
    }

    internal void Dismiss()
    {
        Dismissed?.Invoke();
        Close();
    }
}
