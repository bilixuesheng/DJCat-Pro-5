using System.ComponentModel;
using System.Diagnostics;
using DJCat.Core.Diagnostics;
using DJCat.Core.Home;
using Windows.Win32.Foundation;

namespace DJCat.Platform;

/// <summary>执行一个 Home Action。</summary>
public static class ActionRunner
{
    /// <summary>返回失败的原因，成功是 null。会等到动作做完，在后台线程里调。</summary>
    public static async Task<string?> Run(HomeAction action, CancellationToken cancel)
    {
        try
        {
            switch (action.Kind)
            {
                case ActionKind.Delay:
                    await Task.Delay(TimeSpan.FromSeconds(action.Seconds), cancel).ConfigureAwait(false);
                    return null;
                case ActionKind.Url:
                    Open(action.Address);
                    return null;
                case ActionKind.Path:
                    Open(Environment.ExpandEnvironmentVariables(action.Target));
                    return null;
                case ActionKind.Wallpaper:
                    var picture = Environment.ExpandEnvironmentVariables(action.Target);
                    return File.Exists(picture) ? Wallpaper.Set(picture) : $"找不到壁纸图片 {action.Target}";
                default:
                    using (var process = Start(action))
                    {
                        if (!action.Wait) return null;
                        await process.WaitForExitAsync(cancel).ConfigureAwait(false);
                        return process.ExitCode == 0 ? null : $"进程退出码: {process.ExitCode}";
                    }
            }
        }
        catch (Win32Exception e) when (e.NativeErrorCode == (int)WIN32_ERROR.ERROR_CANCELLED) { return "这个程序需要管理员权限，但没有在 Windows 的提示里点「是」"; }
        catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException or ArgumentException)
        {
            return e.Reason();
        }
    }

    /// <summary>用系统默认的程序打开网址、文件或文件夹。</summary>
    public static void Open(string target) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();

    private static Process Start(HomeAction action)
    {
        if (action.Kind == ActionKind.Program)
        {
            try { return StartProgram(action.Target, action.Arguments, action.WorkingDirectory); }
            catch (Win32Exception e) when (e.NativeErrorCode == (int)WIN32_ERROR.ERROR_ELEVATION_REQUIRED) { return StartProgram(action.Target, action.Arguments, action.WorkingDirectory, elevated: true); }
        }
        // 电教猫没有自己的控制台，要看见窗口时不拦着就行，Windows 会给新进程开一个。
        return Process.Start(new ProcessStartInfo(Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe")
        {
            Arguments = $"/c \"{action.Target}\"", WorkingDirectory = Environment.ExpandEnvironmentVariables(action.WorkingDirectory), UseShellExecute = false, CreateNoWindow = !action.ShowConsole,
        })!;
    }

    /// <summary>打开一个程序，三项里都可以写环境变量。elevated 时弹 UAC，等到有了答复才返回。</summary>
    internal static Process StartProgram(string program, string arguments, string workingDirectory, bool elevated = false)
    {
        var (target, folder) = (Environment.ExpandEnvironmentVariables(program), Environment.ExpandEnvironmentVariables(workingDirectory));
        var start = new ProcessStartInfo(target) { WorkingDirectory = folder.Length > 0 ? folder : FolderOf(target), UseShellExecute = elevated, Verb = elevated ? "runas" : "" }; // CreateProcess 不弹 UAC，ShellExecute 才弹
        foreach (var argument in HomeAction.SplitArguments(arguments)) start.ArgumentList.Add(argument);
        return Process.Start(start)!;
    }

    /// <summary>
    /// 没填工作目录时用程序所在的文件夹，与快捷方式“起始位置”的默认一样；只写了程序名的跟着电教猫。
    /// 文件夹不在时也跟着电教猫：工作目录无效时 Windows 报“目录名称无效”，盖过“找不到文件”。
    /// </summary>
    private static string FolderOf(string target) => Path.IsPathFullyQualified(target) && Path.GetDirectoryName(target) is { } folder && Directory.Exists(folder) ? folder : "";
}
