using System.ComponentModel;
using System.Diagnostics;
using DJCat.Core.AppStore;
using DJCat.Core.Diagnostics;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace DJCat.Platform;

/// <summary>应用市场打开和关闭程序。</summary>
public sealed class AppHost : IAppHost
{
    private CancellationTokenSource? _focusing;

    private sealed class RunningApp(Process process, string program) : IRunningApp
    {
        public Process Process => process;
        public string Program => program;
        public bool HasExited => process.HasExited;

        public void Kill()
        {
            try
            {
                process.Kill();
                process.WaitForExit(5000);
            }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException) { Log.Warn($"结束不了 {Path.GetFileName(program)}", e); }
        }
    }

    public IRunningApp? Start(string program, IReadOnlyList<string> arguments, string folder)
    {
        try { return Run(new(program, arguments) { WorkingDirectory = folder, UseShellExecute = false }); }
        catch (Win32Exception e) when (e.NativeErrorCode == (int)WIN32_ERROR.ERROR_ELEVATION_REQUIRED) { return null; }
    }

    public IRunningApp? StartElevated(string program, IReadOnlyList<string> arguments, string folder)
    {
        // CreateProcess 不弹 UAC，ShellExecute 才弹；它连同进程句柄一起给回来，普通权限靠进程 ID 打不开管理员进程。
        try { return Run(new(program, arguments) { WorkingDirectory = folder, UseShellExecute = true, Verb = "runas" }); }
        catch (Win32Exception e) when (e.NativeErrorCode == (int)WIN32_ERROR.ERROR_CANCELLED) { return null; }
    }

    private static RunningApp Run(ProcessStartInfo start) => new(Process.Start(start)!, start.FileName);

    public void Open(string address) => ActionRunner.Open(address);

    public void Link(string source, string target)
    {
        if (!PInvoke.CreateHardLink(target, source)) File.Copy(source, target);
    }

    public IReadOnlyList<string> ProgramsUnder(string folder) => [.. Processes.Under(folder).Select(p => p.Program)];

    public IReadOnlyList<Survivor> CloseUnder(string folder) => Processes.CloseUnder(folder);

    public void Focus(IRunningApp app)
    {
        var stop = new CancellationTokenSource();
        Interlocked.Exchange(ref _focusing, stop)?.Cancel();
        _ = BringForward((RunningApp)app, stop.Token);
    }

    /// <summary>窗口可能还没出来，找八秒。打开的那个进程可能只是叫醒已有的一份就退了，那就找同名程序的窗口，再给两秒。</summary>
    private static async Task BringForward(RunningApp app, CancellationToken stop)
    {
        var id = (uint)app.Process.Id;
        PInvoke.AllowSetForegroundWindow(id);
        var (deadline, woken) = (Environment.TickCount64 + 8000, false);
        for (var exited = false; !stop.IsCancellationRequested && Environment.TickCount64 < deadline; await Task.Delay(100, CancellationToken.None).ConfigureAwait(false))
        {
            woken = woken || WakeGhostDownloader();
            if (FindWindow() is { IsNull: false } window)
            {
                if (PInvoke.IsIconic(window)) PInvoke.ShowWindow(window, SHOW_WINDOW_CMD.SW_RESTORE); // 最大化着的别缩回去
                PInvoke.BringWindowToTop(window);
                PInvoke.SetForegroundWindow(window);
                return;
            }
            if (exited || !app.HasExited) continue;
            exited = true;
            deadline = Math.Min(deadline, Environment.TickCount64 + 2000);
        }

        HWND FindWindow()
        {
            HWND found = default;
            PInvoke.EnumWindows((window, _) =>
            {
                if (!IsOwn(window) || !PInvoke.IsWindowVisible(window) || !PInvoke.GetWindow(window, GET_WINDOW_CMD.GW_OWNER).IsNull || PInvoke.GetWindowTextLength(window) == 0) return true;
                found = window;
                return false;
            }, 0);
            return found;
        }

        // Ghost Downloader 3 启动后不显示主窗口；它留着一个隐藏的窗口，收到 WM_USER+1 才显示。
        bool WakeGhostDownloader() => PInvoke.FindWindow("GhostDownloaderIPC", null) is { IsNull: false } window && IsOwn(window) && PInvoke.PostMessage(window, PInvoke.WM_USER + 1, 0, 0);

        unsafe bool IsOwn(HWND window)
        {
            uint owner;
            PInvoke.GetWindowThreadProcessId(window, &owner);
            return owner == id || app.HasExited && Path.GetFileName(Processes.Program(owner) ?? "").Equals(Path.GetFileName(app.Program), StringComparison.OrdinalIgnoreCase);
        }
    }
}
