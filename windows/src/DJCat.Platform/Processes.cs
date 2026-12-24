using System.ComponentModel;
using System.Runtime.InteropServices;
using DJCat.Core.AppStore;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;
using Windows.Win32.System.Threading;

namespace DJCat.Platform;

/// <summary>
/// 按可执行文件在哪个文件夹下面找进程、强制结束进程。只是开着里面文件的别的程序不算。
/// 电教猫以普通权限运行，结束不了以管理员身份运行的程序。
/// </summary>
public static class Processes
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    /// <summary>可执行文件在 <paramref name="folder"/> 下面的进程，不含自己。</summary>
    public static List<(uint Id, string Program)> Under(string folder)
    {
        // 安装位置可能是目录联接，进程报的却是真正的路径，两种写法都认。
        string[] roots = [.. new[] { Path.GetFullPath(folder), RealPath(folder) }.OfType<string>().Select(r => Path.TrimEndingDirectorySeparator(r) + Path.DirectorySeparatorChar).Distinct()];
        return [.. All().Where(p => roots.Any(r => p.Program.StartsWith(r, StringComparison.OrdinalIgnoreCase)))];
    }

    /// <summary>强制结束它们，等它们真的退出、放开文件；返回仍在的。</summary>
    public static List<Survivor> CloseUnder(string folder)
    {
        HashSet<uint> denied = [];
        List<SafeFileHandle> closing = [];
        foreach (var (id, _) in Under(folder))
        {
            var process = PInvoke.OpenProcess_SafeHandle(PROCESS_ACCESS_RIGHTS.PROCESS_TERMINATE | PROCESS_ACCESS_RIGHTS.PROCESS_SYNCHRONIZE, false, id);
            if (process.IsInvalid)
            {
                if (Marshal.GetLastPInvokeError() == (int)WIN32_ERROR.ERROR_ACCESS_DENIED) denied.Add(id);
                continue;
            }
            PInvoke.TerminateProcess(process, 1);
            closing.Add(process);
        }
        var deadline = Environment.TickCount64 + (long)Patience.TotalMilliseconds;
        foreach (var process in closing)
        {
            PInvoke.WaitForSingleObject(process, (uint)Math.Max(0, deadline - Environment.TickCount64));
            process.Dispose();
        }
        return [.. Under(folder).Select(p => new Survivor(p.Program, denied.Contains(p.Id)))];
    }

    /// <summary>当前登录会话里开着的程序，不含自己；快速切换用户、远程桌面里别人开着的不算。</summary>
    public static IEnumerable<string> InThisSession()
    {
        var mine = SessionOf((uint)Environment.ProcessId);
        // 普通权限读不出管理员进程的会话，读不出的当成自己这边的：别的用户的进程连可执行文件都看不到。
        return All().Where(p => (SessionOf(p.Id) ?? mine) == mine).Select(p => p.Program);
    }

    private static unsafe uint? SessionOf(uint process)
    {
        uint session;
        return PInvoke.ProcessIdToSessionId(process, &session) ? session : null;
    }

    /// <summary>进程的可执行文件；看不到的是 null。</summary>
    public static string? Program(uint id)
    {
        using var process = PInvoke.OpenProcess_SafeHandle(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, id);
        if (process.IsInvalid) return null;
        var length = 32768u;
        var buffer = new char[length];
        return PInvoke.QueryFullProcessImageName(process, PROCESS_NAME_FORMAT.PROCESS_NAME_WIN32, buffer, ref length) ? new(buffer, 0, (int)length) : null;
    }

    private static unsafe IEnumerable<(uint Id, string Program)> All()
    {
        var ids = new uint[4096];
        uint size;
        fixed (uint* first = ids)
            if (!PInvoke.EnumProcesses(first, (uint)(ids.Length * sizeof(uint)), &size)) throw new Win32Exception();
        return ids.Take((int)size / sizeof(uint)).Where(id => id != 0 && id != Environment.ProcessId).Select(id => (id, Program(id))).Where(p => p.Item2 is not null)!;
    }

    /// <summary>去掉目录联接和 subst 以后真正的路径；打不开是 null。</summary>
    internal static string? RealPath(string path)
    {
        using var handle = PInvoke.CreateFile(path, 0, FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE | FILE_SHARE_MODE.FILE_SHARE_DELETE, null, FILE_CREATION_DISPOSITION.OPEN_EXISTING, FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_BACKUP_SEMANTICS, null);
        if (handle.IsInvalid) return null;
        var buffer = new char[32768];
        var length = PInvoke.GetFinalPathNameByHandle(handle, buffer, GETFINALPATHNAMEBYHANDLE_FLAGS.FILE_NAME_NORMALIZED);
        return length == 0 ? null : new string(buffer, 0, (int)length).Replace(@"\\?\UNC\", @"\\").Replace(@"\\?\", "");
    }
}
