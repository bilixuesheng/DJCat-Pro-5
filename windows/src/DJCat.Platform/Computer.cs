using System.ComponentModel;
using System.Diagnostics;
using DJCat.Core.Diagnostics;

namespace DJCat.Platform;

/// <summary>这台电脑。</summary>
public static class Computer
{
    /// <summary>关机，返回关不了的原因。有程序拦着时 Windows 会自己把它们列出来问。</summary>
    /// <param name="instead">探测用：不真的关机，改为运行这个程序。</param>
    public static async Task<string?> ShutDown(string? instead = null)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(instead ?? Path.Combine(Environment.SystemDirectory, "shutdown.exe"), ["/s", "/t", "0"]) { UseShellExecute = false, CreateNoWindow = true })!;
            await process.WaitForExitAsync();
            return process.ExitCode == 0 ? null : new Win32Exception(process.ExitCode).Reason();
        }
        catch (Win32Exception e) { return e.Reason(); }
    }
}
