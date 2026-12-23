using System.Reflection;
using DJCat.Core;
using DJCat.Core.Diagnostics;
using DJCat.Core.Storage;
using DJCat.Platform;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace DJCat.App;

/// <summary>进程入口：数据目录、日志、单实例和设置都在 WinUI 起来之前备好。</summary>
public static class Program
{
    public const string Name = "电教猫 Pro 6";
    public static string Version { get; } = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
    internal static string LocalAppData { get; } = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    internal static ErrorReports? Errors { get; private set; }

    /// <summary>退出时把数据搬到这里，换成另一种存储模式。</summary>
    internal static string? MoveDataTo { get; set; }

    [STAThread]
    private static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Die((e.ExceptionObject as Exception)!);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("后台任务出错", e.Exception);
            e.SetObserved();
        };

        var folder = DataFolder.Locate(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar), LocalAppData);
        Log.Open(new LogFiles(folder));
        Errors = new ErrorReports(folder.App, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Version, () => MachineIdentity.Id,
#if DEBUG
            null);
#else
            ServerApi.At("error-reports"));
#endif
        LeaveProgramFolder();

        using var instance = SingleInstance.TryStart();
        if (instance is null) return;
        if (SingleInstance.IsPro5Running)
        {
            NativeDialog.Inform(Name, "电教猫 Pro 5 正在运行。\n\n两个版本共用同一份设置，请先在托盘图标上右键退出 Pro 5，再打开 Pro 6。");
            return;
        }

        Log.Info($"{Name} {Version} 启动，{Environment.OSVersion.VersionString}，数据在 {folder.Root}");
        WinRT.ComWrappersSupport.InitializeComWrappers();
        // 界面只有中文。不说明的话，非中文的 Windows 会给一部分汉字挑日文字体，同一个词里粗细不一。
        Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = "zh-CN";
        Application.Start(p =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App(folder, instance, silent: args.Contains("--silence"));
        });
        Log.Info(MoveDataTo is null ? "退出" : $"退出，数据搬到 {MoveDataTo}");
        Log.Close(); // 日志也在要搬的文件夹里，开着就搬不动
        if (MoveDataTo is null) return;
        try { StorageMigration.Run(folder, MoveDataTo); }
        catch (Exception e)
        {
            Errors.Report(e);
            NativeDialog.Error(Name, $"没能切换配置存储模式，数据仍在原来的位置：\n\n{e.Reason()}");
        }
    }

    /// <summary>
    /// 从电教猫打开的程序会继承它的工作目录。留在程序目录里的话，那些程序开着期间 Windows 不让给程序目录改名，更新就整次退回。
    /// </summary>
    private static void LeaveProgramFolder()
    {
        foreach (var folder in (string[])[Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Path.GetTempPath()])
        {
            try
            {
                Environment.CurrentDirectory = folder;
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
    }

    /// <summary>不能再运行下去的错误：记下来，告诉用户，结束。</summary>
    public static void Die(Exception e)
    {
        Log.Error("无法继续运行", e);
        Log.Close();
        Errors?.Report(e); // 用户看消息框的时候发
        NativeDialog.Error(Name, $"{Name}遇到错误，需要关闭：\n\n{e.Message}\n\n详细信息已写进数据目录的 Log 文件夹。");
        Environment.Exit(1);
    }
}
