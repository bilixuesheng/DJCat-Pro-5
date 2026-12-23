using DJCat.App.Home;
using DJCat.App.Display;
using DJCat.App.Projection;
using DJCat.App.Shell;
using DJCat.App.Timers;
using DJCat.Core.Diagnostics;
using DJCat.Core.Home;
using DJCat.Core.Projection;
using DJCat.Core.Settings;
using DJCat.Core.Storage;
using DJCat.Core.Time;
using DJCat.Platform;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App;

/// <summary>一直在的那些东西。</summary>
internal sealed record Services(AppSettings Settings, DataFolder Folder, Theme Theme, Clock Clock, TimeSync Sync, HomeBoard Board, CardRunner Runner);

/// <summary>
/// 组合根：一直在的东西（设置、主题、托盘）归它，窗口用到时才建。关闭主窗口只是藏起来，从托盘退出才结束。
/// </summary>
public partial class App : Application
{
    private readonly DataFolder _folder;
    private readonly SingleInstance _instance;
    private readonly bool _silent;
    private readonly DispatcherQueue _queue = DispatcherQueue.GetForCurrentThread();
    private SettingsFile _file = null!;
    private Services _services = null!;
    private TrayIcon _tray = null!;
    private MainWindow? _window;
    private readonly Dictionary<Type, DisplayWindow> _displays = []; // 开着的展示窗口，每种至多一扇
    private bool _started;

    public App(DataFolder folder, SingleInstance instance, bool silent)
    {
        (_folder, _instance, _silent) = (folder, instance, silent);
        UnhandledException += (_, e) =>
        {
            if (!_started) return; // 还没起来就出错，交给 Program 说明后结束
            e.Handled = true;
            Log.Error("未处理的程序异常", e.Exception);
            _window?.Notify(InfoBarSeverity.Error, "软件可能遇到异常", e.Exception.Message, 10);
        };
        InitializeComponent();
    }

    public AppSettings Settings { get; private set; } = null!;

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
        try { Start(); }
        catch (Exception e) { Program.Die(e); }
    }

    private void Start()
    {
        _file = new SettingsFile(_folder.Settings);
        if (_file.CorruptCopy is { } copy) Log.Warn($"设置文件读不懂，已改用默认设置，原文件留在 {copy}");
        _file.SaveFailed += e => Log.Warn("设置存盘失败，稍后再试", e);
        Settings = new AppSettings(_file, OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000));
        SettingsMigration.Run(Settings);

        var clock = new Clock(Settings.Time, TimeProvider.System);
        var board = new HomeBoard(Settings.HomePage, new HashSet<string> { "全屏投送", "考试倒计时", "全屏时钟" }); // 做好一项加一项
        _services = new Services(Settings, _folder, new Theme(Settings.Personalization), clock, new TimeSync(Settings.Time, clock, TimeProvider.System, Ntp.AskAsync), board, new CardRunner(board));
        _services.Sync.Start();
        _services.Runner.Failed += failures =>
        {
            ShowMainWindow();
            _window!.Notify(InfoBarSeverity.Error, "卡片执行完成但有失败动作", string.Join("；", failures));
        };

        _tray = new TrayIcon(Path.Combine(_folder.App, "Assets", "logo.ico"), Name(Settings.Personalization.TrayTooltip.Value));
        Settings.Personalization.TrayTooltip.Changed += text => _tray.Tooltip = Name(text);
        _tray.Clicked += ShowMainWindow;
        _tray.MenuRequested += at =>
        {
            switch (_tray.ShowMenu(at, "主页", null, "退出程序"))
            {
                case 0: ShowMainWindow(); break;
                case 2: Quit(); break;
            }
        };
        _instance.WhenOpenedAgain(() => _queue.TryEnqueue(ShowMainWindow));

        _started = true;
        // 上次投送着就断电或被关掉了：设了要恢复就接着投，主窗口先不出来。
        if (new ProjectionRecord(Settings.Projection).Unfinished() is { } unfinished) Project(unfinished);
        else if (!_silent) ShowMainWindow();
    }

    private static string Name(string custom) => custom.Trim() is { Length: > 0 } name ? name : Program.Name;

    private void ShowMainWindow()
    {
        if (_window is null)
        {
            _window = new MainWindow(_services);
            _window.ProjectionRequested += Project;
            _window.CountdownRequested += plan => Display(new CountdownWindow(plan, Settings, _services.Theme), Settings.Countdown);
            _window.ClockRequested += () => Display(new ClockWindow(_services.Clock, Settings, _services.Theme), Settings.Clock, Settings.Clock.StartWindowed.Value);
        }
        _window.Open();
    }

    private void Project(ProjectionSnapshot snapshot)
    {
        var record = new ProjectionRecord(Settings.Projection);
        var projection = new ProjectionWindow(snapshot, Settings, _services.Theme, _folder.Root);
        projection.EditRequested += () =>
        {
            record.End();
            ShowMainWindow();
            _window!.Edit(snapshot);
        };
        projection.Dismissed += () =>
        {
            record.End();
            _window?.LeaveEditor();
        };
        record.Begin(snapshot);
        Display(projection, Settings.Projection);
    }

    /// <summary>打开一扇展示窗口，主窗口让开；同一种的旧窗口（比如收成了悬浮按钮的）换成这一扇。</summary>
    private void Display(DisplayWindow window, DisplaySettings settings, bool windowed = false)
    {
        var kind = window.GetType();
        _displays.GetValueOrDefault(kind)?.Close();
        _displays[kind] = window;
        window.Closed += (_, _) =>
        {
            if (_displays.GetValueOrDefault(kind) == window) _displays.Remove(kind);
        };
        window.Dismissed += () =>
        {
            _window?.GoHome();
            if (settings.ShowMainWindowAfterClose.Value) ShowMainWindow();
        };
        window.Start(windowed);
        _window?.HideToTray();
    }

    private void Quit()
    {
        _tray.Dispose();
        _services.Sync.Stop();
        _services.Runner.Shutdown();
        foreach (var window in _displays.Values.ToList()) window.Close();
        _window?.CloseForGood();
        try { _file.Dispose(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("退出时设置没能存盘", e); }
        Exit();
    }
}
