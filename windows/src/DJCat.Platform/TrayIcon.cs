using System.Drawing;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace DJCat.Platform;

/// <summary>Tray Icon。只管图标、提示和点击，菜单由调用方弹；它的窗口一直都在，关机的消息也从这里来。属于创建它的线程，那个线程要有消息循环。</summary>
public sealed unsafe partial class TrayIcon : IDisposable
{
    private const uint Callback = PInvoke.WM_APP + 1, Id = 1;

    private readonly MessageWindow _window;
    private readonly uint _taskbarCreated = PInvoke.RegisterWindowMessage("TaskbarCreated");
    private SystemIcon? _icon;
    private string _tooltip;

    /// <summary>有了图标才露面。</summary>
    public TrayIcon(string tooltip)
    {
        _tooltip = tooltip;
        _window = new MessageWindow("DJCatPro6Tray", OnMessage);
    }

    /// <summary>左键点了图标，手指轻点也是；参数是菜单该从屏幕上的哪里弹出来。</summary>
    public event Action<Point>? Clicked;

    /// <summary>Windows 问能不能关机或注销，别的程序可能马上就要关了；也可能有程序不肯，最后没关成。</summary>
    public event Action? SessionEndAsked;

    /// <summary>真的要关机或注销了，返回以后进程随时会被结束。</summary>
    public event Action? SessionEnding;

    /// <summary>右键、长按或键盘要求菜单；参数同上。</summary>
    public event Action<Point>? MenuRequested;

    public string Tooltip
    {
        get => _tooltip;
        set
        {
            _tooltip = value;
            var data = Data(NOTIFY_ICON_DATA_FLAGS.NIF_TIP | NOTIFY_ICON_DATA_FLAGS.NIF_SHOWTIP);
            PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_MODIFY, data);
        }
    }

    /// <summary>显示这个图标；它要一直留到换下一个或托盘图标没了。</summary>
    public void Show(SystemIcon icon)
    {
        var isNew = _icon is null;
        _icon = icon;
        if (isNew) Add();
        else PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_MODIFY, Data(NOTIFY_ICON_DATA_FLAGS.NIF_ICON));
    }

    /// <summary>
    /// 点在了哪里。手指点任务栏时 Win11 不移动鼠标指针，报来的可能是指针上次停的地方；不在图标上就当作点了图标正中。
    /// </summary>
    private Point At(WPARAM wParam)
    {
        var at = new Point((short)(wParam.Value & 0xFFFF), (short)(wParam.Value >> 16 & 0xFFFF));
        var me = new NOTIFYICONIDENTIFIER { cbSize = (uint)sizeof(NOTIFYICONIDENTIFIER), hWnd = _window.Handle, uID = Id };
        if (PInvoke.Shell_NotifyIconGetRect(me, out var rect).Failed || rect.Width <= 0) return at; // 收进了没展开的那一格里，或者资源管理器没起来
        var icon = Rectangle.FromLTRB(rect.left, rect.top, rect.right, rect.bottom);
        return icon.Contains(at) ? at : new(icon.X + icon.Width / 2, icon.Y + icon.Height / 2);
    }

    private void Add()
    {
        var data = Data(NOTIFY_ICON_DATA_FLAGS.NIF_MESSAGE | NOTIFY_ICON_DATA_FLAGS.NIF_ICON | NOTIFY_ICON_DATA_FLAGS.NIF_TIP | NOTIFY_ICON_DATA_FLAGS.NIF_SHOWTIP);
        PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_ADD, data);
        data.Anonymous.uVersion = PInvoke.NOTIFYICON_VERSION_4;
        PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_SETVERSION, data);
    }

    private NOTIFYICONDATAW Data(NOTIFY_ICON_DATA_FLAGS flags) => new()
    {
        cbSize = (uint)sizeof(NOTIFYICONDATAW), hWnd = _window.Handle, uID = Id, uFlags = flags, uCallbackMessage = Callback, hIcon = _icon?.Small ?? default,
        szTip = _tooltip.Length < 128 ? _tooltip : _tooltip[..127],
    };

    private LRESULT? OnMessage(uint message, WPARAM wParam, LPARAM lParam)
    {
        if (message == _taskbarCreated && _icon is not null) Add(); // 资源管理器重启了
        if (message == PInvoke.WM_QUERYENDSESSION) SessionEndAsked?.Invoke();
        if (message == PInvoke.WM_ENDSESSION && wParam.Value != 0) SessionEnding?.Invoke();
        if (message != Callback) return null;
        switch ((uint)lParam.Value & 0xFFFF)
        {
            case PInvoke.NIN_SELECT or PInvoke.NIN_SELECT + 1 /* NIN_KEYSELECT */:
                Clicked?.Invoke(At(wParam));
                break;
            case PInvoke.WM_CONTEXTMENU:
                MenuRequested?.Invoke(At(wParam));
                break;
        }
        return new LRESULT(0);
    }

    public void Dispose()
    {
        PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_DELETE, Data(0));
        _window.Dispose();
    }
}
