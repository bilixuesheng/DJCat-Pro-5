using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security;
using Windows.Win32.System.Threading;

namespace DJCat.Probe;

/// <summary>从管理员权限的探测里启动一个普通权限（中完整性）的程序。</summary>
internal static unsafe class Ordinary
{
    public static Process Start(string exe, string[] arguments, string? server = null)
    {
        if (server is not null) Environment.SetEnvironmentVariable("DJCATAI_API_BASE_URL", server); // 子进程照抄这里的环境变量
        HANDLE own, token;
        Must(PInvoke.OpenProcessToken(PInvoke.GetCurrentProcess(), TOKEN_ACCESS_MASK.TOKEN_ALL_ACCESS, &own));
        Must(PInvoke.DuplicateTokenEx(own, TOKEN_ACCESS_MASK.TOKEN_ALL_ACCESS, null, SECURITY_IMPERSONATION_LEVEL.SecurityImpersonation, TOKEN_TYPE.TokenPrimary, &token));
        PSID medium;
        fixed (char* text = "S-1-16-8192") Must(PInvoke.ConvertStringSidToSid(text, &medium));
        var label = new TOKEN_MANDATORY_LABEL { Label = new() { Sid = medium, Attributes = 0x20 } }; // SE_GROUP_INTEGRITY
        Must(PInvoke.SetTokenInformation(token, TOKEN_INFORMATION_CLASS.TokenIntegrityLevel, &label, (uint)sizeof(TOKEN_MANDATORY_LABEL)));

        var startup = new STARTUPINFOW { cb = (uint)sizeof(STARTUPINFOW) };
        PROCESS_INFORMATION started;
        fixed (char* line = string.Join(' ', arguments.Prepend(exe).Select(a => $"\"{a}\"")) + '\0', folder = System.IO.Path.GetDirectoryName(exe))
            Must(PInvoke.CreateProcessAsUser(token, default, line, null, null, false, 0, null, folder, &startup, &started));
        var process = Process.GetProcessById((int)started.dwProcessId);
        _ = process.SafeHandle; // 拿着句柄，退出以后还问得到结果
        foreach (var handle in (ReadOnlySpan<HANDLE>)[own, token, started.hThread, started.hProcess]) PInvoke.CloseHandle(handle);
        return process;
    }

    private static void Must(BOOL done)
    {
        if (!done) throw new ProbeFailed($"普通权限的程序没有启动：{Marshal.GetLastPInvokeErrorMessage()}");
    }
}
