using System.Runtime.InteropServices;
using DJCat.App.Home;
using DJCat.App.Display;
using DJCat.App.Projection;
using DJCat.App.Schedule;
using DJCat.App.Shell;
using DJCat.App.Timers;
using DJCat.App.Tray;
using DJCat.Core;
using DJCat.Core.AI;
using DJCat.Core.AppStore;
using DJCat.Core.Compatibility;
using DJCat.Core.Diagnostics;
using DJCat.Core.Home;
using DJCat.Core.Markdown;
using DJCat.Core.Network;
using DJCat.Core.Projection;
using DJCat.Core.Schedule;
using DJCat.Core.Settings;
using DJCat.Core.Speech;
using DJCat.Core.Storage;
using DJCat.Core.Theming;
using DJCat.Core.Time;
using DJCat.Core.Tray;
using DJCat.Core.Update;
using DJCat.Platform;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App;

/// <summary>一直在的那些东西。</summary>
internal sealed record Services(AppSettings Settings, DataFolder Folder, Theme Theme, AppFont Font, Clock Clock, TimeSync Sync, HomeBoard Board, TrayShortcuts Shortcuts, AppIcons Icons, CardRunner Runner, StoreSession Store, RelocationSession Relocation, PastedImages Pasted, AIMarkdown AI, Schedules Schedule, Housekeeping Keeper, UpdateSession Updates, AntiPopupBlock AntiPopupBlock);

/// <summary>WinUI 起来之前就备好的。</summary>
internal sealed record Groundwork(DataFolder Folder, SettingsFile File, AppSettings Settings, Clock Clock, AntiPopupBlock AntiPopupBlock);

/// <summary>各类 Scheduled Task 和到点时做事的那几样。</summary>
internal sealed record Schedules(Scheduler Scheduler, TaskList<BroadcastTask> Broadcasts, BroadcastQueue Audio, EdgeSpeech Edge, AutoTasks Auto, TaskList<ShutdownTask> Shutdowns, ShutdownRunner Shutdown);

/// <summary>
/// 组合根：一直在的东西（设置、主题、托盘）归它，窗口用到时才建。关闭主窗口只是藏起来，从托盘退出才结束。
/// </summary>
public partial class App : Application
{
    /// <summary>关机被人拦下以后，过多久接着守护。</summary>
    private static readonly TimeSpan AfterSessionEnd = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan BeforeUpdater = TimeSpan.FromMinutes(1);
    private readonly DataFolder _folder;
    private readonly SettingsFile _file;
    private readonly Clock _clock;
    private readonly AntiPopupBlock _antiPopupBlock;
    private readonly SingleInstance _instance;
    private readonly bool _silent;
    private readonly string? _movedFrom;
    private readonly DispatcherQueue _queue = DispatcherQueue.GetForCurrentThread();
    private TrayIcon _tray = null!;
    private LiveIcon _trayIcon = null!;
    private MemoryRelease _memory = null!;
    private MainWindow? _window;
    private readonly Dictionary<Type, DisplayWindow> _displays = []; // 开着的展示窗口，每种至多一扇
    private readonly CancellationTokenSource _quitting = new();
    private TaskHost _tasks = null!;
    private bool _started, _leaving;
    private Action? _missed; // 主窗口还没建时要说的一句话，建好了再说

    /// <param name="movedFrom">刚换了存储模式，原来的数据留在这里。</param>
    internal App(Groundwork ground, SingleInstance instance, bool silent, string? movedFrom)
    {
        (_folder, _file, Settings, _clock, _antiPopupBlock) = ground;
        (_instance, _silent, _movedFrom) = (instance, silent, movedFrom);
        UnhandledException += (_, e) =>
        {
            if (!_started) return; // 还没起来就出错，交给 Program 说明后结束
            e.Handled = true;
            Log.Error("未处理的程序异常", e.Exception);
            Program.Errors!.Report(e.Exception);
            var logs = new Button { Content = "打开日志目录" };
            logs.Click += (_, _) => Services.Keeper.OpenLogs();
            _window?.Notify(InfoBarSeverity.Error, "软件可能遇到异常", "报错会在联网时自动发给开发者。", 8, logs);
        };
        InitializeComponent();
    }

    /// <summary>界面从这里取长期活着的东西：页面由 Frame 自己新建，构造时传不进参数。</summary>
    internal static Services Services { get; private set; } = null!;

    public AppSettings Settings { get; }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
        try { Start(); }
        catch (Exception e) { Program.Die(e); }
    }

    private void Start()
    {
        var font = new AppFont(Settings.Personalization, new SystemFonts());
        var (clock, theme) = (_clock, new Theme(Settings.Personalization, font));
        var board = new HomeBoard(Settings.HomePage);
        var icons = new AppIcons(Settings.Personalization, Settings.Tray, Path.Combine(_folder.App, "Assets"));
        var (web, location) = (Web.Create(), new InstallLocation(Settings.AppStore, _folder.Programs));
        var images = new ImageCache(_folder.AppStoreCache, web, StoreImage.Check);
        var (host, messages) = (new AppHost(), new Messages(this));
        var apps = new ApplicationStore(location, host, RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x86_64");
        _tasks = new(this);
        var store = new StoreSession(apps, location, new StoreApi(web, ServerApi.Root), images, Settings.HomePage.PinnedApplicationCards, _folder.AppStoreDownloads, messages);
        var relocation = new RelocationSession(location, Settings.AppStore, _file, _folder, store, host, messages, FolderAccess.GrantModify);
        store.ImageReady += _ => board.Refresh();
        var ai = new AIMarkdown(web, ServerApi.Root, () => MachineIdentity.Id, Settings.AIMarkdown, (source, cancel) => Picture.ForAI(ImageAddress.Parse(source, _folder.Root), cancel));
        var (updating, mirrors) = (new UpdateFolder(_folder.App), Mirrors.Usual(web));
        Services = new Services(Settings, _folder, theme, font, clock, new TimeSync(Settings.Time, clock, TimeProvider.System, Ntp.AskAsync), board, new TrayShortcuts(Settings.Tray, board), icons, new CardRunner(board), store, relocation, new PastedImages(_folder, clock, ImageDownload.Fetch, Picture.Format), ai, Schedule(web, theme, clock, messages, board, location), new Housekeeping(_folder, new AppCache(store, images, new LogFiles(_folder)), new StorageSwitch(_folder, _folder.Other(Program.LocalAppData), store, location, host, messages), MoveData), new UpdateSession(new UpdateApi(web, mirrors, ServerApi.Root, Program.Version), mirrors, web, updating, host, messages, TimeProvider.System, () => _antiPopupBlock.Disguise), _antiPopupBlock);
        var auto = Services.Schedule.Auto;
        store.IsGuarded = auto.IsGuarding;
        auto.Failed += (task, problem) =>
        {
            Log.Warn($"自动任务“{task}”执行失败：{problem}");
            if (_leaving) return;
            ShowMainWindow();
            _window!.Notify(InfoBarSeverity.Error, "自动任务执行失败", $"{task}：{problem}");
        };
        var updates = Services.Updates;
        updates.Closing += () => auto.Guard.Hold(BeforeUpdater); // 刚关掉的程序被拉回来，更新器就换不了文件夹
        updates.Handed += Quit;
        _antiPopupBlock.Handed += Quit;
        if (updating.TakeFailure() is { } failure) messages.Show(NoticeLevel.Warning, "更新未完成", $"{failure}。当前仍是原版本，可稍后重试更新。", 8);
        if (_antiPopupBlock.Problem is { Length: > 0 } problem) messages.Show(NoticeLevel.Error, AntiPopupBlock.Title, problem, 5);
        _ = updates.Start(Settings.Software.CheckUpdateAtStartUp.Value);
        Services.Sync.Start();
        CheckIn();
        TidyStore(apps);
        Services.Runner.Failed += failures =>
        {
            ShowMainWindow();
            _window!.Notify(InfoBarSeverity.Error, "卡片执行完成但有失败动作", string.Join("；", failures));
        };

        _tray = new TrayIcon(Name(Settings.Personalization.TrayTooltip.Value));
        Settings.Personalization.TrayTooltip.Changed += text => _tray.Tooltip = Name(text);
        _trayIcon = new LiveIcon(icons, () => icons.Tray, _tray.Show);
        var menu = new TrayMenu(Settings, Services.Shortcuts, icons, theme, _folder.HomeCardIcons);
        menu.HomeChosen += ShowMainWindow;
        menu.CardChosen += OpenFromTray;
        menu.QuitChosen += Leave;
        _tray.Clicked += at =>
        {
            if (Settings.Tray.LeftClickAction.Value == TrayLeftClick.ShowMenu) menu.Show(at);
            else ShowMainWindow();
        };
        _tray.MenuRequested += menu.Show;
        // 关机、注销时程序一个个退出，退掉的不能又被拉起来；有人拦下了这次关机，过一会儿再接着守。
        _tray.SessionEndAsked += () => auto.Guard.Hold(AfterSessionEnd);
        _tray.SessionEnding += () =>
        {
            auto.Guard.Shutdown();
            try { _file.Flush(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("关机时设置没能存盘", e); }
        };
        Settings.Software.AutoRun.Changed += RunAtLogin.Set; // 改不动注册表时照未处理的异常办：记日志、上报、提示

        _memory = Memory();
        _instance.WhenOpenedAgain(() => _queue.TryEnqueue(ShowMainWindow));

        _started = true;
        // 上次投送着就断电或被关掉了：设了要恢复就接着投，主窗口先不出来。
        if (new ProjectionRecord(Settings.Projection).Unfinished() is { } unfinished) Project(unfinished);
        else if (!_silent) ShowMainWindow();
        if (_silent)
        {
            _memory.StartedSilently();
            auto.Guard.Hold(ProcessGuard.StartupHold); // 要守的程序可能也在开机自启
        }
        auto.Guard.Start();
        _ = Services.Schedule.Scheduler.Run(_quitting.Token); // 主窗口开没开过，到点的任务都有人管；没做成的要打开主窗口说，所以等别的都起来了
        _ = auto.Runner.Happened(SoftwareEvent.Start);
        if (_silent) _ = auto.Runner.Happened(SoftwareEvent.SilentStart);
        var (last, before) = (new ProjectionRecord(Settings.Projection).Last?.Content ?? "", DateTime.UtcNow);
        Task.Run(() => Services.Pasted.Tidy(last, before)); // 出错只记日志
        Task.Run(RepairUninstall);
        if (_movedFrom is not null) TellMoved(_movedFrom);
        if (_folder.PortableRefused) _window?.Notify(InfoBarSeverity.Warning, "配置存储模式", "由于当前目录权限限制，无法使用便携版模式，已自动切换为安装版。可在设置中手动切换。", 8);
    }

    private void RepairUninstall()
    {
        try { UninstallEntry.Repair(_folder.App, Program.Name, Program.Version); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { Log.Warn("没能更新 Windows 里的卸载入口，下次启动再试", e); }
    }

    /// <summary>告诉服务端这台电脑打开了一次（Last Seen），第一次还会分到 Machine Code。没网时一直重试到成功或退出。</summary>
    private async void CheckIn()
    {
        try { await Services.AI.Register(TimeProvider.System, _quitting.Token); }
        catch (OperationCanceledException) { }
    }

    private Schedules Schedule(HttpClient web, Theme theme, Clock clock, Messages messages, HomeBoard board, InstallLocation location)
    {
        var s = Settings.Schedule;
        var edge = new EdgeSpeech(web, TimeProvider.System);
        var audio = new BroadcastQueue(new Speaker(Path.Combine(_folder.App, "Assets", "Sounds"), edge).Play);
        audio.Failed += (task, e) => messages.Show(NoticeLevel.Error, $"“{task.Name}”播报失败", e is HttpRequestException ? "连不上在线语音，请检查网络连接后重试。" : e.Reason(), 8);
        audio.Finished += () => Ticker.After(TimeSpan.FromSeconds(2), Platform.Memory.Collect);
        var broadcasts = new TaskList<BroadcastTask>(s.BroadcastTasks, s.BroadcastTasksEnabled, BroadcastTask.Read, t => t.Write());
        var scheduler = new Scheduler(clock, TimeProvider.System);
        scheduler.Add(ScheduledTaskKind.Broadcast, broadcasts, Scheduler.CatchUp, task => _ = audio.Add(task));
        var auto = new AutoTasks(s, board, clock, location, _tasks, scheduler);
        var shutdowns = new TaskList<ShutdownTask>(s.ShutdownTasks, s.ShutdownTasksEnabled, ShutdownTask.Read, t => t.Write());
        var shutdown = new ShutdownRunner(shutdowns, new ShutdownHost(theme, () =>
        {
            auto.Guard.Hold(AfterSessionEnd);
            return Computer.ShutDown(Environment.GetEnvironmentVariable("DJCAT_SHUTDOWN"));
        }), TimeProvider.System);
        shutdown.Failed += problem => messages.Show(NoticeLevel.Error, "定时关机失败", problem, 8);
        scheduler.Add(ScheduledTaskKind.Shutdown, shutdowns, Scheduler.ShutdownCatchUp, task => _ = shutdown.Run(task));
        return new(scheduler, broadcasts, audio, edge, auto, shutdowns, shutdown);
    }

    private void TellMoved(string old)
    {
        var open = new Button { Content = "打开所在文件夹" };
        open.Click += (_, _) => ActionRunner.Open(Path.GetDirectoryName(old)!);
        _window?.Notify(InfoBarSeverity.Success, $"已切换到{(_folder.IsPortable ? "便携版" : "安装版")}", $"原来的数据还留在「{old}」，确认没问题后可以删掉。", 15, open);
    }

    /// <summary>收拾上次没搬完、没装完的应用，看看装着的有没有更新，把主页卡片缺的图标补回来。</summary>
    private async void TidyStore(ApplicationStore apps)
    {
        await Services.Relocation.Recover();
        try { await Task.Run(apps.Recover); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("收拾没装完的应用失败", e); }
        if (Settings.Software.CheckUpdateAtStartUp.Value) _ = Services.Store.Start(TimeProvider.System);
        await Services.Store.RefillPins();
    }

    /// <summary>应用市场要说的话，显示在主窗口上。</summary>
    private sealed class Messages(App app) : IMessages
    {
        public void Show(NoticeLevel level, string title, string text, int seconds)
        {
            void Notify() => app._window!.Notify(level switch { NoticeLevel.Success => InfoBarSeverity.Success, NoticeLevel.Warning => InfoBarSeverity.Warning, NoticeLevel.Error => InfoBarSeverity.Error, _ => InfoBarSeverity.Informational }, title, text, seconds);
            if (app._window is { AppWindow.IsVisible: true }) Notify();
            else app._missed = Notify; // 藏在托盘里时说了也没人看见，等打开再说
        }

        public Task<bool> Ask(string title, string text, string yes) => app._window?.Ask(title, text, yes) ?? Task.FromResult(false);
    }

    /// <summary>自动任务要做的事。</summary>
    private sealed class TaskHost(App app) : IHomeTaskHost
    {
        public Task? Open(string card)
        {
            var board = Services.Board;
            if (board.Cards.All(c => c.Key != card)) return null;
            if (board.Pinned(card) is { } pinned) return OpenApplication(pinned);
            if (board.Custom(card) is { } custom) return Services.Runner.IsRunning(custom.Id) ? null : Services.Runner.Start(custom.Id);
            if (card == "全屏时钟") app.ShowClock();
            else
            {
                app.ShowMainWindow();
                app._window!.OpenCard(card);
            }
            return Task.CompletedTask;
        }

        private async Task OpenApplication(PinnedCard card)
        {
            if (!await Services.Store.OpenPinned(card) && !app._leaving) app.ShowMainWindow(); // 为什么没打开写在主窗口上
        }

        public void Close(string card)
        {
            var kind = card switch { "全屏投送" => typeof(ProjectionWindow), "考试倒计时" => typeof(CountdownWindow), "全屏时钟" => typeof(ClockWindow), _ => null };
            if (kind is null) app._window?.Leave(card);
            else app._displays.GetValueOrDefault(kind)?.Dismiss();
        }

        public Task<string?> Execute(HomeAction action, CancellationToken cancel) => ActionRunner.Run(action, cancel);
        public string? SetWallpaper(string picture) => Wallpaper.Set(picture);
    }

    private MemoryRelease Memory()
    {
        // 探测不等十分钟，用环境变量把每次等待都换成几秒。
        TimeSpan? soon = int.TryParse(Environment.GetEnvironmentVariable("DJCAT_RELEASE_SECONDS"), out var seconds) ? TimeSpan.FromSeconds(seconds) : null;
        var before = Platform.Memory.Now;
        Ticker timer = null!;
        var memory = new MemoryRelease(() =>
        {
            before = Platform.Memory.Now;
            if (_window is null) return true;
            if (!_window.CanRelease) return false;
            CloseWindow();
            return true;
        }, () => _displays.Count > 0, () => _queue.TryEnqueue(DispatcherQueuePriority.Low, () => Task.Run(() => Platform.Memory.Trim(before))), after =>
        {
            if (after is null) timer.Stop();
            else timer.Start(soon ?? after.Value);
        });
        timer = new(memory.Tick);
        return memory;
    }

    /// <summary>点了托盘菜单里的一张主页卡片。</summary>
    private async void OpenFromTray(HomeCard card)
    {
        if (Services.Board.Custom(card.Key) is not { } custom || !Services.Runner.IsRunning(custom.Id)) _ = _tasks.Open(card.Key);
        else
        {
            ShowMainWindow();
            if (await _window!.Ask("卡片正在运行", "是否再运行一遍该卡片的动作？", "运行")) await Services.Runner.Start(custom.Id);
        }
    }

    private static string Name(string custom) => custom.Trim() is { Length: > 0 } name ? name : Program.Name;

    private void ShowMainWindow()
    {
        if (_window is null)
        {
            _window = new MainWindow(Services);
            _window.ProjectionRequested += Project;
            _window.CountdownRequested += plan => Display(new CountdownWindow(plan, Settings, Services.Theme), Settings.Countdown);
            _window.ClockRequested += ShowClock;
            _window.AppWindow.Changed += (window, e) =>
            {
                if (!e.DidVisibilityChange || _window is null) return;
                _memory.WindowChanged(window.IsVisible);
                if (!window.IsVisible) Platform.Memory.Collect(); // 不等到关窗口那时：开着时收过一遍，关掉的窗口才一次就放得掉
            };
        }
        _window.Open();
        _missed?.Invoke();
        _missed = null;
    }

    private void ShowClock() => Display(new ClockWindow(Services.Clock, Settings, Services.Theme), Settings.Clock, Settings.Clock.StartWindowed.Value);

    private void Project(ProjectionSnapshot snapshot)
    {
        var record = new ProjectionRecord(Settings.Projection);
        var projection = new ProjectionWindow(snapshot, Settings, Services.Theme, _folder.Root);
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
            Ticker.After(TimeSpan.FromSeconds(2), Platform.Memory.Collect); // 等主窗口露面以后再收
        };
        window.Dismissed += () =>
        {
            _window?.GoHome();
            if (settings.ShowMainWindowAfterClose.Value) ShowMainWindow();
        };
        window.Start(windowed);
        _window?.HideToTray();
    }

    private void CloseWindow()
    {
        var window = _window;
        _window = null;
        window?.CloseForGood();
    }

    /// <summary>从托盘退出：先做完“电教猫关闭时”的自动任务。等着的时候再点一次就不等了。</summary>
    private async void Leave()
    {
        try
        {
            if (_leaving) return;
            _leaving = true;
            var auto = Services.Schedule.Auto;
            auto.Guard.Shutdown(); // 那些任务可能正要关掉守着的程序
            var work = auto.Runner.Happened(SoftwareEvent.Quit);
            if (!work.IsCompleted) _window?.Notify(InfoBarSeverity.Informational, "正在退出", "正在执行“电教猫关闭时”的自动任务。从托盘再点一次“退出程序”就不等了。", 60);
            await work;
        }
        finally { Quit(); }
    }

    private void Quit()
    {
        if (Stop(CloseWindow)) Exit();
    }

    /// <summary>切换存储模式：别的都停下，只留主窗口显示进度，搬完重新打开。</summary>
    private async void MoveData()
    {
        if (!Stop(_window!.Hold)) return;
        var storage = Services.Keeper.Storage;
        Log.Info($"数据搬到 {storage.Target}");
        Log.Close(); // 日志也在要搬的文件夹里，开着就搬不动
        Program.Reopen = await MovingDialog.Run(_window, storage) is { } old ? [Program.MovedFrom, old] : [];
        Exit();
    }

    /// <summary>停下一切，最后把设置存盘。已经在退出是 false。</summary>
    /// <param name="settle">主窗口把该存的存好。</param>
    private bool Stop(Action settle)
    {
        if (_quitting.IsCancellationRequested) return false;
        _quitting.Cancel();
        Services.Schedule.Auto.Guard.Shutdown();
        Services.Schedule.Auto.Runner.Stop();
        Services.Schedule.Shutdown.Stop();
        Services.Schedule.Audio.Stop();
        _tray.Dispose();
        _trayIcon.Dispose();
        Services.Updates.Stop();
        Services.Sync.Stop();
        Services.Relocation.Stop();
        Services.Store.Dispose();
        Services.Runner.Shutdown();
        foreach (var window in _displays.Values.ToList()) window.Close();
        settle();
        try { _file.Dispose(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("退出时设置没能存盘", e); }
        return true;
    }
}
