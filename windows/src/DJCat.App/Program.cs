using System.Diagnostics;
using System.Reflection;
using DJCat.Core;
using DJCat.Core.Compatibility;
using DJCat.Core.Diagnostics;
using DJCat.Core.Settings;
using DJCat.Core.Storage;
using DJCat.Core.Time;
using DJCat.Platform;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace DJCat.App;

/// <summary>进程入口：数据目录、日志、单实例和设置都在 WinUI 起来之前备好。</summary>
public static class Program
{
    public const string Name = "电教猫 Pro";
    public static string Version { get; } = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
    /// <summary>主窗口默认的标题；正式版以前多一个 Beta。</summary>
    internal static string Title { get; } = Version.Contains('-') ? Name + " Beta" : Name;
    internal static string LocalAppData { get; } = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    internal static ErrorReports? Errors { get; private set; }

    /// <summary>退出以后带着这些参数重新打开。</summary>
    internal static string[]? Reopen { get; set; }

    internal const string MovedFrom = "--moved-from";

    [STAThread]
    private static void Main(string[] args)
    {
        Run(args);
        // 单实例的锁已经放开，才能再开一个。
        if (Reopen is not null) Process.Start(Environment.ProcessPath!, Reopen);
    }

    private static void Run(string[] args)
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
            NativeDialog.Inform(Name, "旧版电教猫（Pro 5）正在运行。\n\n新旧两版共用同一份设置，请先在旧版的托盘图标上右键退出，再打开这一版。");
            return;
        }

        Log.Info($"{Name} {Version} 启动，{Environment.OSVersion.VersionString}，数据在 {folder.Root}");
        var (silent, movedFrom) = (args.Contains("--silence"), args is [MovedFrom, var old] ? old : null);
        var ground = Prepare(folder);
        var block = ground.AntiPopupBlock;
        if (movedFrom is null && (block.Rotate(silent) || block.Recover(silent))) // 刚搬完数据的有话要说，换名等下次
        {
            ground.File.Dispose();
            Log.Close();
            return;
        }

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = Shell.Theme.Language; // WinUI 自己的文字（菜单、提示）也用中文
        Application.Start(p =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App(ground, instance, silent, movedFrom);
        });
        Log.Info("退出");
        Log.Close();
    }

    private static Groundwork Prepare(DataFolder folder)
    {
        var file = new SettingsFile(folder.Settings);
        if (file.CorruptCopy is { } copy) Log.Warn($"设置文件读不懂，已改用默认设置，原文件留在 {copy}");
        file.SaveFailed += e => Log.Warn("设置存盘失败，稍后再试", e);
        var settings = new AppSettings(file, OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000));
        SettingsMigration.Run(settings);
        var (clock, program) = (new Clock(settings.Time, TimeProvider.System), Environment.ProcessPath!);
        return new(folder, file, settings, clock, new AntiPopupBlock(settings.Compatibility, file, clock, new AppHost(), program, Name, () => FileVersionInfo.GetVersionInfo(program).ProductName));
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
        NativeDialog.Error(Name, $"{Name}遇到错误，需要关闭：\n\n{e.Reason()}\n\n详细信息已写进数据目录的 Log 文件夹。");
        Environment.Exit(1);
    }
}
