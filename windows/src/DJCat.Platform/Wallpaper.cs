using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.UI.WindowsAndMessaging;

namespace DJCat.Platform;

/// <summary>当前用户的桌面壁纸。</summary>
public static class Wallpaper
{
    /// <summary>
    /// 所有屏幕换成同一张，契合度沿用 Windows 当前设置；返回失败的原因。Windows 要转码图片并通知所有窗口，可能要一会儿，只在后台线程里调用。
    /// 壁纸被组策略锁定时 Windows 照样回答成功，这里看不出来。
    /// </summary>
    public static unsafe string? Set(string path)
    {
        fixed (char* text = Path.GetFullPath(path))
        {
            return PInvoke.SystemParametersInfo(SYSTEM_PARAMETERS_INFO_ACTION.SPI_SETDESKWALLPAPER, 0, text, SYSTEM_PARAMETERS_INFO_UPDATE_FLAGS.SPIF_UPDATEINIFILE | SYSTEM_PARAMETERS_INFO_UPDATE_FLAGS.SPIF_SENDCHANGE)
                ? null
                : $"Windows 没能换上壁纸：{Marshal.GetLastPInvokeErrorMessage()}";
        }
    }
}
