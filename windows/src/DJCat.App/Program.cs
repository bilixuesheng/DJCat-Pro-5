using System.Diagnostics;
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

    /// <summary>退出时照它把数据搬到另一种存储模式的位置。</summary>
    internal static StorageSwitch? Switching { get; set; }

    private const string MovedFrom = "--moved-from";

    [STAThread]
    private static void Main(string[] args)
    {
        Run(args);
        // 单实例的锁已经放开，才能再开一个。
        if (Switching is not null) Process.Start(Environment.ProcessPath!, MoveData(Switching) is { } old ? new[] { MovedFrom, old } : []);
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
            _ = new App(folder, instance, silent: args.Contains("--silence"), movedFrom: args is [MovedFrom, var old] ? old : null);
        });
        Log.Info(Switching is null ? "退出" : $"退出，数据搬到 {Switching.Target}");
        Log.Close(); // 日志也在要搬的文件夹里，开着就搬不动
    }

    /// <summary>搬数据，久了出进度窗口。返回原来的数据现在放在哪里；没搬成是 null。</summary>
    private static string? MoveData(StorageSwitch storage)
    {
        var copied = 0L;
        using var cancel = new CancellationTokenSource();
        var work = Task.Run(() => StorageMigration.Run(storage.Folder, storage.Target, done => Volatile.Write(ref copied, done), cancel.Token));
        ProgressDialog.Wait(work, Name, "正在切换配置存储模式", () =>
        {
            var done = Math.Min(Volatile.Read(ref copied), storage.Size);
            return ((double)done / Math.Max(1, storage.Size), $"正在复制数据：{AppCache.Describe(done)} / {AppCache.Describe(storage.Size)}");
        }, cancel.Cancel);
        try { return work.GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { return null; }
        catch (Exception e)
        {
            Errors!.Report(e);
            NativeDialog.Error(Name, $"没能切换配置存储模式，数据仍在原来的位置：\n\n{e.Reason()}");
            return null;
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
        NativeDialog.Error(Name, $"{Name}遇到错误，需要关闭：\n\n{e.Reason()}\n\n详细信息已写进数据目录的 Log 文件夹。");
        Environment.Exit(1);
    }
}
