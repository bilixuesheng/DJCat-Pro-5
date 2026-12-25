using System.ComponentModel;
using DJCat.Core;
using DJCat.Core.Diagnostics;
using DJCat.Core.Schedule;
using Windows.Win32.Foundation;

namespace DJCat.Platform;

/// <summary>进程守护看进程、打开程序的那一头。</summary>
public sealed class GuardHost : IGuardHost
{
    public IReadOnlySet<string>? Running()
    {
        try { return Processes.InThisSession().Select(WindowsPath.Key).ToHashSet(); }
        catch (Win32Exception e)
        {
            Log.Warn("列不出正在运行的程序，进程守护跳过这一次", e);
            return null;
        }
    }

    /// <summary>进程报的是真正的路径；填的可能经过目录联接或 subst 出来的盘。</summary>
    public string Identify(string program) => WindowsPath.Key(Processes.RealPath(program) ?? program);

    public GuardStop? Launch(GuardedProgram program)
    {
        if (!File.Exists(program.FullPath)) return GuardStop.Missing;
        try
        {
            ActionRunner.StartProgram(program.Path, program.Arguments, program.Folder).Dispose();
            return null;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == (int)WIN32_ERROR.ERROR_ELEVATION_REQUIRED) { return GuardStop.NeedsElevation; }
        catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException) { return GuardStop.Unstartable(e.Reason()); }
    }
}
