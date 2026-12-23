using Windows.Win32;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.HiDpi;

namespace DJCat.Platform;

/// <summary>屏幕的缩放比例，300% 是 3。</summary>
public static class WindowScale
{
    /// <param name="monitor">HMONITOR。</param>
    public static double OfMonitor(nint monitor) =>
        PInvoke.GetDpiForMonitor(new HMONITOR(monitor), MONITOR_DPI_TYPE.MDT_EFFECTIVE_DPI, out var x, out _).Succeeded ? x / 96.0 : 1;
}
