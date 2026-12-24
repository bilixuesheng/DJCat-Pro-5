using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;

namespace DJCat.Platform;

/// <summary>让窗口隐身：它照常打开、拿到焦点、画画，只是人看不见。</summary>
public static unsafe class WindowCloak
{
    public static void Set(nint window, bool on)
    {
        BOOL value = on;
        PInvoke.DwmSetWindowAttribute(new HWND(window), DWMWINDOWATTRIBUTE.DWMWA_CLOAK, &value, (uint)sizeof(BOOL));
    }
}
