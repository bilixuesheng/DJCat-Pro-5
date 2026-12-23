using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace DJCat.Platform;

/// <summary>系统消息框：界面还没起来或已经起不来时也能用。</summary>
public static class NativeDialog
{
    public static void Error(string title, string text) => Show(title, text, MESSAGEBOX_STYLE.MB_ICONERROR);
    public static void Inform(string title, string text) => Show(title, text, MESSAGEBOX_STYLE.MB_ICONINFORMATION);

    private static void Show(string title, string text, MESSAGEBOX_STYLE icon) =>
        PInvoke.MessageBox(HWND.Null, text, title, icon | MESSAGEBOX_STYLE.MB_TOPMOST | MESSAGEBOX_STYLE.MB_SETFOREGROUND);
}
