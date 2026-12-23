using System.ComponentModel;
using System.Diagnostics;
using DJCat.Core.Diagnostics;
using Windows.Win32.Foundation;

namespace DJCat.Platform;

public static class FolderAccess
{
    /// <summary>
    /// 弹 UAC，以管理员身份运行 icacls，给本机所有用户修改 <paramref name="folder"/> 和里面全部内容的权限；点了「否」是 null。
    /// 标准用户在 UAC 里输入的是管理员账号，提权出来的“当前用户”不是老师自己，所以授给 Users 组；用 SID，组名随系统语言变。
    /// </summary>
    public static bool? GrantModify(string folder)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "icacls.exe"), [folder, "/grant", "*S-1-5-32-545:(OI)(CI)M", "/Q"]) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden })!;
            process.WaitForExit();
            return process.ExitCode == 0;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == (int)WIN32_ERROR.ERROR_CANCELLED) { return null; }
        catch (Win32Exception e)
        {
            Log.Warn($"没能取得 {folder} 的权限", e);
            return false;
        }
    }
}
