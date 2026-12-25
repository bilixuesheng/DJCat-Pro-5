using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.Win32;
using Windows.Win32.UI.WindowsAndMessaging;

namespace DJCat.Probe;

/// <summary>垫在电教猫后面的一整块洋红色，任何露出来的桌面都一眼可见；也数一数有几次点击穿到了它上面。</summary>
internal sealed class Desk : IDisposable
{
    private Window _window = null!;
    private int _clicks;

    public Desk()
    {
        var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            _window = new Window { Title = "desk", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Background = Brushes.Magenta, ShowInTaskbar = false, Left = 0, Top = 0, Width = SystemParameters.PrimaryScreenWidth, Height = SystemParameters.PrimaryScreenHeight, Content = new System.Windows.Controls.Border() }; // 没有内容就不会有 ContentRendered
            _window.PreviewMouseDown += (_, _) => Interlocked.Increment(ref _clicks);
            _window.ContentRendered += (_, _) => ready.Set();
            _window.Show();
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        ready.Wait();
    }

    public int Clicks => Volatile.Read(ref _clicks);

    /// <summary>原样露出来的洋红色。</summary>
    public static bool IsBare((byte R, byte G, byte B) p) => p.R > 235 && p.G < 20 && p.B > 235;

    /// <summary>洋红色或者压了一层阴影的洋红色。</summary>
    public static bool IsDesk((byte R, byte G, byte B) p) => p.G < 20 && Math.Abs(p.R - p.B) < 12 && p.R > 100;

    /// <summary>标题恰好是这个的窗口，没有是 0。</summary>
    public static unsafe nint Find(string title) => (nint)PInvoke.FindWindow(null, title).Value;

    /// <summary>这一类的窗口，没有是 0。</summary>
    public static unsafe nint FindClass(string name) => (nint)PInvoke.FindWindow(name, null).Value;

    /// <summary>这一点上最靠前的顶层窗口是哪一类。</summary>
    public static unsafe string ClassAt(int x, int y)
    {
        var name = stackalloc char[256];
        return new(name, 0, PInvoke.GetClassName(new(At(x, y)), name, 256));
    }

    /// <summary>这一点上最靠前的顶层窗口。</summary>
    public static unsafe nint At(int x, int y) => (nint)PInvoke.GetAncestor(PInvoke.WindowFromPoint(new(x, y)), GET_ANCESTOR_FLAGS.GA_ROOT).Value;

    /// <summary>这一点上最靠前的是不是这扇窗口，或者从它里面弹出来的菜单、浮层。</summary>
    public static unsafe bool IsOf(nint window, int x, int y) => At(x, y) == window || (nint)PInvoke.GetAncestor(PInvoke.WindowFromPoint(new(x, y)), GET_ANCESTOR_FLAGS.GA_ROOTOWNER).Value == window;

    public static unsafe nint Foreground() => (nint)PInvoke.GetForegroundWindow().Value;

    public void Dispose() => _window.Dispatcher.InvokeShutdown();
}
