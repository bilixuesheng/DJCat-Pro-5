using System.ComponentModel;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace DJCat.Platform;

/// <summary>一个从不显示的窗口，用来收只发给窗口的消息（托盘、任务栏重建、关机）。属于创建它的线程。</summary>
internal sealed unsafe partial class MessageWindow : IDisposable
{
    internal delegate LRESULT? Handler(uint message, WPARAM wParam, LPARAM lParam);

    private readonly WNDPROC _proc; // 交给系统的只是指针，要自己留着
    private readonly Handler _handler;

    /// <param name="className">窗口类名，全系统可见，别的程序按它找得到这个窗口。</param>
    /// <param name="handler">返回 null 表示按系统默认处理。</param>
    public MessageWindow(string className, Handler handler)
    {
        (_handler, _proc) = (handler, Proc);
        var instance = PInvoke.GetModuleHandle((PCWSTR)null);
        fixed (char* name = className)
        {
            var type = new WNDCLASSEXW { cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(), lpfnWndProc = _proc, hInstance = instance, lpszClassName = name };
            if (PInvoke.RegisterClassEx(type) == 0) throw new Win32Exception();
            // 不能用 HWND_MESSAGE：TaskbarCreated 这类广播只发给顶层窗口。
            Handle = PInvoke.CreateWindowEx(WINDOW_EX_STYLE.WS_EX_TOOLWINDOW, name, null, WINDOW_STYLE.WS_POPUP, 0, 0, 0, 0, HWND.Null, HMENU.Null, instance, null);
        }
        if (Handle.IsNull) throw new Win32Exception();
    }

    public HWND Handle { get; }

    private LRESULT Proc(HWND window, uint message, WPARAM wParam, LPARAM lParam) =>
        _handler(message, wParam, lParam) ?? PInvoke.DefWindowProc(window, message, wParam, lParam);

    public void Dispose() => PInvoke.DestroyWindow(Handle);
}
