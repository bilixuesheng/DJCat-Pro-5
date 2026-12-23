using Windows.Win32;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.HiDpi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace DJCat.Platform;

/// <summary>屏幕的缩放比例，300% 是 3。</summary>
public static class WindowScale
{
    /// <param name="monitor">HMONITOR。</param>
    public static double OfMonitor(nint monitor) =>
        PInvoke.GetDpiForMonitor(new HMONITOR(monitor), MONITOR_DPI_TYPE.MDT_EFFECTIVE_DPI, out var x, out _).Succeeded ? x / 96.0 : 1;

    /// <summary>Windows 在窗口左、右、下三边外面留的、看不见却算在窗口大小里的那一圈有多宽，单位是像素。</summary>
    public static int HiddenEdge(double scale)
    {
        var dpi = (uint)Math.Round(scale * 96);
        return PInvoke.GetSystemMetricsForDpi(SYSTEM_METRICS_INDEX.SM_CXSIZEFRAME, dpi) + PInvoke.GetSystemMetricsForDpi(SYSTEM_METRICS_INDEX.SM_CXPADDEDBORDER, dpi) - 1; // 最里面一像素是看得见的边线
    }
}
