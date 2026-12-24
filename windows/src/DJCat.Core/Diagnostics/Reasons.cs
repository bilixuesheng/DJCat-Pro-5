using System.ComponentModel;

namespace DJCat.Core.Diagnostics;

public static class Reasons
{
    /// <summary>给人看的原因。.NET 自己的说明只有英文，Windows 报的错换成 Windows 的说法，跟着系统语言走。</summary>
    public static string Reason(this Exception e) => e switch
    {
        Win32Exception w => new Win32Exception(w.NativeErrorCode).Message,
        IOException or UnauthorizedAccessException when (e.HResult >> 16 & 0x1FFF) == 7 => new Win32Exception(e.HResult & 0xFFFF).Message, // 7 是 FACILITY_WIN32
        _ => e.Message,
    };
}
