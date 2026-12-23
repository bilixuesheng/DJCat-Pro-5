using System.Drawing;
using System.Runtime.InteropServices;
using DJCat.Core.Display;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.Controls;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace DJCat.Platform;

/// <summary>窗口露出来的形状：里面能点，外面点得穿。</summary>
public enum StageShape { Rectangle, Ellipse }

/// <summary>
/// 把一个窗口变成占满屏幕的透明舞台，卡片在上面怎么动都不用改窗口尺寸。平时按卡片的形状裁掉其余部分，别的程序照常能点；
/// 动画和拖动期间不裁。所有坐标都是逻辑像素，原点是屏幕左上角。
/// </summary>
public sealed unsafe partial class StageWindow : IDisposable
{
    private readonly HWND _window;
    private readonly SUBCLASSPROC _proc; // 交给系统的只是指针，要自己留着
    private HMONITOR _monitor;
    private bool _coversTaskbar;

    /// <param name="window">还没显示过的窗口。</param>
    public StageWindow(nint window)
    {
        (_window, _proc) = (new HWND(window), Proc);
        PInvoke.SetWindowLongPtr(_window, WINDOW_LONG_PTR_INDEX.GWL_STYLE, unchecked((nint)(uint)(WINDOW_STYLE.WS_POPUP | WINDOW_STYLE.WS_CLIPCHILDREN | WINDOW_STYLE.WS_CLIPSIBLINGS)));
        PInvoke.SetWindowSubclass(_window, _proc, 1, 0);
        Set(DWMWINDOWATTRIBUTE.DWMWA_WINDOW_CORNER_PREFERENCE, (int)DWM_WINDOW_CORNER_PREFERENCE.DWMWCP_DONOTROUND);
        Set(DWMWINDOWATTRIBUTE.DWMWA_BORDER_COLOR, unchecked((int)PInvoke.DWMWA_COLOR_NONE));
        Set(DWMWINDOWATTRIBUTE.DWMWA_TRANSITIONS_FORCEDISABLED, 1); // 显示和隐藏不要系统的淡入淡出
        MakeTransparent();
        MoveTo(PInvoke.MonitorFromPoint(default, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTOPRIMARY));

        // Win10 不认识圆角和边框颜色，不管结果。
        void Set(DWMWINDOWATTRIBUTE attribute, int value) => PInvoke.DwmSetWindowAttribute(_window, attribute, &value, sizeof(int));
    }

    /// <summary>分辨率、缩放、任务栏变了，或者窗口换了屏幕：卡片要重新摆。</summary>
    public event Action? ScreenChanged;

    public double Scale { get; private set; } = 1;
    /// <summary>整块屏幕。</summary>
    public Box Screen { get; private set; }
    /// <summary>屏幕去掉任务栏。</summary>
    public Box Work { get; private set; }

    /// <summary>
    /// 窗口正好和屏幕一样大时，Windows 把它当全屏程序，任务栏让到后面；别的时候少一个像素，免得只是窗口化也把任务栏盖住。
    /// </summary>
    public bool CoversTaskbar
    {
        set
        {
            if (_coversTaskbar == value) return;
            _coversTaskbar = value;
            Fit();
        }
    }

    public bool Topmost { set => PInvoke.SetWindowPos(_window, new HWND(value ? -1 : -2) /* HWND_TOPMOST、HWND_NOTOPMOST */, 0, 0, 0, 0, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE); }

    public void Show(bool activate)
    {
        PInvoke.ShowWindow(_window, activate ? SHOW_WINDOW_CMD.SW_SHOW : SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
        if (activate) PInvoke.SetForegroundWindow(_window);
    }

    /// <summary>只留下这一块，null 是整个舞台。留下的部分画面不动，所以随时可以换。</summary>
    public void Clip(Box? box, StageShape shape = StageShape.Rectangle)
    {
        if (box is not { } b)
        {
            _ = PInvoke.SetWindowRgn(_window, default(HRGN), true);
            return;
        }
        // 往外取整：边上半透明的那圈像素要留着。
        int left = (int)Math.Floor(b.X * Scale), top = (int)Math.Floor(b.Y * Scale), right = (int)Math.Ceiling(b.Right * Scale), bottom = (int)Math.Ceiling(b.Bottom * Scale);
        var region = shape == StageShape.Ellipse ? PInvoke.CreateEllipticRgn(left - 1, top - 1, right + 2, bottom + 2) : PInvoke.CreateRectRgn(left, top, right, bottom);
        if (PInvoke.SetWindowRgn(_window, region, true) == 0) PInvoke.DeleteObject(region); // 成功后归系统
    }

    /// <summary>舞台搬到这一点所在的屏幕。</summary>
    /// <returns>是不是换了屏幕。</returns>
    public bool FollowTo(Point pointer)
    {
        var monitor = PInvoke.MonitorFromPoint(pointer, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);
        if (monitor == _monitor) return false;
        MoveTo(monitor);
        return true;
    }

    /// <summary>屏幕坐标（物理像素）换成舞台上的逻辑像素。</summary>
    public (double X, double Y) FromScreen(Point point)
    {
        PInvoke.GetWindowRect(_window, out var rect);
        return ((point.X - rect.left) / Scale, (point.Y - rect.top) / Scale);
    }

    public static Point Pointer => PInvoke.GetCursorPos(out var point) ? point : default;

    private void MoveTo(HMONITOR monitor)
    {
        _monitor = monitor;
        Fit();
    }

    private void Fit()
    {
        var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        if (!PInvoke.GetMonitorInfo(_monitor, ref info)) // 屏幕拔掉了
        {
            _monitor = PInvoke.MonitorFromPoint(default, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTOPRIMARY);
            PInvoke.GetMonitorInfo(_monitor, ref info);
        }
        Scale = WindowScale.OfMonitor((nint)_monitor.Value);
        var (screen, work) = (info.rcMonitor, info.rcWork);
        Screen = new(0, 0, screen.Width / Scale, screen.Height / Scale);
        Work = new((work.left - screen.left) / Scale, (work.top - screen.top) / Scale, work.Width / Scale, work.Height / Scale);
        // 跨到缩放不同的屏幕时系统会按新缩放再改一次尺寸，所以摆两遍。
        for (var i = 0; i < 2; i++)
            PInvoke.SetWindowPos(_window, default, screen.left, screen.top, screen.Width, screen.Height - (_coversTaskbar ? 0 : 1), SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_FRAMECHANGED);
    }

    /// <summary>没有画东西的地方透出后面的桌面：告诉 DWM 按每个像素的透明度合成，窗口自己的底涂成透明的黑。</summary>
    private void MakeTransparent()
    {
        PInvoke.DwmExtendFrameIntoClientArea(_window, new MARGINS());
        var nothing = PInvoke.CreateRectRgn(-2, -2, -1, -1);
        PInvoke.DwmEnableBlurBehindWindow(_window, new DWM_BLURBEHIND { dwFlags = PInvoke.DWM_BB_ENABLE | PInvoke.DWM_BB_BLURREGION, fEnable = true, hRgnBlur = nothing });
        PInvoke.DeleteObject(nothing);
    }

    private LRESULT Proc(HWND window, uint message, WPARAM wParam, LPARAM lParam, nuint id, nuint data)
    {
        switch (message)
        {
            case PInvoke.WM_ERASEBKGND:
                PInvoke.GetClientRect(window, out var client);
                _ = PInvoke.FillRect(new HDC((void*)wParam.Value), &client, new HBRUSH(PInvoke.GetStockObject(GET_STOCK_OBJECT_FLAGS.BLACK_BRUSH).Value));
                return new LRESULT(1);
            case PInvoke.WM_NCCALCSIZE when wParam.Value != 0:
                return new LRESULT(0); // 没有标题栏和边框，整个窗口都是客户区
            case PInvoke.WM_DWMCOMPOSITIONCHANGED:
                MakeTransparent();
                break;
            case PInvoke.WM_DISPLAYCHANGE or PInvoke.WM_DPICHANGED or PInvoke.WM_SETTINGCHANGE:
                var result = PInvoke.DefSubclassProc(window, message, wParam, lParam);
                var before = (Scale, Screen, Work);
                Fit();
                if (before != (Scale, Screen, Work)) ScreenChanged?.Invoke();
                return result;
        }
        return PInvoke.DefSubclassProc(window, message, wParam, lParam);
    }

    public void Dispose() => PInvoke.RemoveWindowSubclass(_window, _proc, 1);
}
