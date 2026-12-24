using System.ComponentModel;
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
    private HICON _icon;
    private string _tooltip;

    /// <param name="iconFile">.ico 文件。</param>
    public TrayIcon(string iconFile, string tooltip)
    {
        _tooltip = tooltip;
        _window = new MessageWindow("DJCatPro6Tray", OnMessage);
        _icon = Load(iconFile);
        Add();
    }

    /// <summary>左键点了图标，手指轻点也是。</summary>
    public event Action? Clicked;

    /// <summary>Windows 问能不能关机或注销，别的程序可能马上就要关了；也可能有程序不肯，最后没关成。</summary>
    public event Action? SessionEndAsked;

    /// <summary>真的要关机或注销了，返回以后进程随时会被结束。</summary>
    public event Action? SessionEnding;

    /// <summary>右键、长按或键盘要求菜单；参数是屏幕上的位置。</summary>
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

    public void SetIcon(string iconFile)
    {
        var old = _icon;
        _icon = Load(iconFile);
        var data = Data(NOTIFY_ICON_DATA_FLAGS.NIF_ICON);
        PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_MODIFY, data);
        PInvoke.DestroyIcon(old);
    }

    private static HICON Load(string file)
    {
        fixed (char* name = file)
        {
            var icon = PInvoke.LoadImage(HINSTANCE.Null, name, GDI_IMAGE_TYPE.IMAGE_ICON,
                PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXSMICON), PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CYSMICON), IMAGE_FLAGS.LR_LOADFROMFILE);
            return icon.IsNull ? throw new Win32Exception() : new HICON(icon.Value);
        }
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
        cbSize = (uint)sizeof(NOTIFYICONDATAW), hWnd = _window.Handle, uID = Id, uFlags = flags, uCallbackMessage = Callback, hIcon = _icon,
        szTip = _tooltip.Length < 128 ? _tooltip : _tooltip[..127],
    };

    private LRESULT? OnMessage(uint message, WPARAM wParam, LPARAM lParam)
    {
        if (message == _taskbarCreated) Add(); // 资源管理器重启了
        if (message == PInvoke.WM_QUERYENDSESSION) SessionEndAsked?.Invoke();
        if (message == PInvoke.WM_ENDSESSION && wParam.Value != 0) SessionEnding?.Invoke();
        if (message != Callback) return null;
        switch ((uint)lParam.Value & 0xFFFF)
        {
            case PInvoke.NIN_SELECT or PInvoke.NIN_SELECT + 1 /* NIN_KEYSELECT */:
                Clicked?.Invoke();
                break;
            case PInvoke.WM_CONTEXTMENU:
                MenuRequested?.Invoke(new((short)(wParam.Value & 0xFFFF), (short)(wParam.Value >> 16 & 0xFFFF)));
                break;
        }
        return new LRESULT(0);
    }

    /// <summary>弹一个系统菜单，返回点了第几项；没点返回 -1。null 是分隔线。</summary>
    public int ShowMenu(Point at, params string?[] items)
    {
        var menu = PInvoke.CreatePopupMenu();
        try
        {
            for (var i = 0; i < items.Length; i++)
                fixed (char* text = items[i])
                    PInvoke.AppendMenu(menu, text is null ? MENU_ITEM_FLAGS.MF_SEPARATOR : MENU_ITEM_FLAGS.MF_STRING, (nuint)(i + 1), text);
            PInvoke.SetForegroundWindow(_window.Handle); // 否则点别处时菜单不收
            var chosen = PInvoke.TrackPopupMenuEx(menu, (uint)(TRACK_POPUP_MENU_FLAGS.TPM_RETURNCMD | TRACK_POPUP_MENU_FLAGS.TPM_RIGHTBUTTON), at.X, at.Y, _window.Handle, null);
            return chosen.Value - 1;
        }
        finally { PInvoke.DestroyMenu(menu); }
    }

    public void Dispose()
    {
        PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_DELETE, Data(0));
        _window.Dispose();
        PInvoke.DestroyIcon(_icon);
    }
}
