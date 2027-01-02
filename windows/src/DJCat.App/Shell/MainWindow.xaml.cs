using DJCat.App.Credits;
using DJCat.App.Home;
using DJCat.App.Preferences;
using DJCat.App.Projection;
using DJCat.App.Schedule;
using DJCat.App.Store;
using DJCat.App.Timers;
using DJCat.Core.AppStore;
using DJCat.Core.Compatibility;
using DJCat.Core.Home;
using DJCat.Core.Projection;
using DJCat.Core.Settings;
using DJCat.Core.Time;
using DJCat.Core.Update;
using DJCat.Platform;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Graphics;
using WinRT.Interop;

namespace DJCat.App.Shell;

public sealed partial class MainWindow : Window
{
    private readonly Services _services;
    private readonly AppSettings _settings;
    private readonly Setting<string> _geometry;
    private readonly Bindings _bindings = new();
    private readonly LiveIcon _icon;
    private readonly Frame _host = new() { IsNavigationStackEnabled = false };
    private readonly Dictionary<string, Page> _pages = []; // 第一次打开时才建，之后由 Frame 留着
    private Page? _page;

    internal MainWindow(Services services)
    {
        var settings = services.Settings;
        (_services, _settings, _geometry) = (services, settings, settings.Software.Geometry);
        InitializeComponent();
        Layout.Page = _host;
        var pages = ElementCompositionPreview.GetElementVisual(_host);
        pages.Clip = pages.Compositor.CreateInsetClip(); // 推移的页面不画到侧边栏上
        Layout.Picked += Show;
        Layout.Back.Click += (_, _) => GoBack();
        Root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            if (e.GetCurrentPoint(Root).Properties.IsXButton1Pressed && Layout.Back is { Visibility: Visibility.Visible, IsEnabled: true }) GoBack(); // 鼠标侧面的后退键
        }), handledEventsToo: true);
        Place();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(Layout.TitleArea);
        Layout.TitleArea.SizeChanged += (_, _) => PlaceSearchBox();
        SearchBox.LayoutUpdated += LetSearchBoxThrough;
        _icon = new LiveIcon(services.Icons, () => services.Icons.App, icon =>
        {
            icon.PutOn(WindowNative.GetWindowHandle(this));
            Layout.Logo = icon.File;
            if (Splash.Visibility == Visibility.Visible) Splash.Logo = icon.File;
        });
        services.Theme.Follow(Root);
        Layout.Follow(settings.Personalization, _bindings);
        _bindings.Follow(settings.Personalization.WindowTitle, _ => Title = Layout.Title);
        _bindings.Follow(settings.Personalization.BackgroundEffect, effect =>
        {
            SystemBackdrop = effect switch
            {
                BackgroundEffect.Mica when MicaController.IsSupported() => new MicaBackdrop(),
                BackgroundEffect.MicaAlt when MicaController.IsSupported() => new MicaBackdrop { Kind = MicaKind.BaseAlt },
                BackgroundEffect.Acrylic or BackgroundEffect.Aero when DesktopAcrylicController.IsSupported() => new DesktopAcrylicBackdrop(),
                _ => null,
            };
            Layout.IsSeeThrough = SystemBackdrop is not null;
        });
        _bindings.Watch(settings.Personalization.ShowCreditsPage, on =>
        {
            if (!on && Layout.Selected == MainLayout.Credits) GoHome();
        });
        services.Relocation.Noticed += OnRelocation;
        services.Updates.Changed += TellUpdate;
        services.Updates.Changed += MarkUpdates;
        services.Store.Changed += MarkUpdates;
        MarkUpdates();
        Root.ActualThemeChanged += (_, _) => TintCaptionButtons();
        TintCaptionButtons();
        AppWindow.Closing += OnClosing;
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs e)
    {
        e.Cancel = true; // 关闭只是藏起来
        HideToTray();
    }

    /// <summary>回到上次的位置；上次的屏幕不在了就在主屏幕正中。设置里存的是看得见的那一块，单位是逻辑像素，与 Pro 5 相同。</summary>
    private void Place()
    {
        var saved = _geometry.Value.Split(',').Select(part => int.TryParse(part, out var n) ? n : 0).ToArray();
        var screen = DisplayArea.Primary;
        var (size, at) = (new SizeInt32(800, 450), (PointInt32?)null);
        if (saved is [var x, var y, > 0 and var w, > 0 and var h])
        {
            var found = DisplayArea.GetFromPoint(new((int)((x + w / 2) * WindowScale.OfMonitor(Win32Interop.GetMonitorFromDisplayId(DisplayArea.Primary.DisplayId))), (int)((y + h / 2) * WindowScale.OfMonitor(Win32Interop.GetMonitorFromDisplayId(DisplayArea.Primary.DisplayId)))), DisplayAreaFallback.None);
            if (found is not null) (screen, size, at) = (found, new(w, h), new(x, y));
        }
        var scale = WindowScale.OfMonitor(Win32Interop.GetMonitorFromDisplayId(screen.DisplayId));
        var edge = WindowScale.HiddenEdge(scale);
        if (AppWindow.Presenter is OverlappedPresenter presenter) (presenter.PreferredMinimumWidth, presenter.PreferredMinimumHeight) = ((int)(700 * scale) + 2 * edge, (int)(400 * scale) + edge);
        var area = screen.WorkArea;
        int width = Math.Min((int)(size.Width * scale), area.Width), height = Math.Min((int)(size.Height * scale), area.Height);
        var (left, top) = at is { } p ? ((int)(p.X * scale), (int)(p.Y * scale)) : (area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2);
        AppWindow.MoveAndResize(new(left - edge, top, width + 2 * edge, height + edge));
    }

    /// <summary>右上角的系统按钮默认跟系统的深浅，这里跟软件的。</summary>
    private void TintCaptionButtons() =>
        AppWindow.TitleBar.PreferredTheme = Root.ActualTheme == ElementTheme.Dark ? TitleBarTheme.Dark : TitleBarTheme.Light;

    private void Remember()
    {
        if (AppWindow.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Restored }) return;
        var scale = Root.XamlRoot.RasterizationScale;
        var edge = WindowScale.HiddenEdge(scale);
        int Logical(int pixels) => (int)Math.Round(pixels / scale);
        _geometry.Value = $"{Logical(AppWindow.Position.X + edge)},{Logical(AppWindow.Position.Y)},{Logical(AppWindow.Size.Width - 2 * edge)},{Logical(AppWindow.Size.Height - edge)}";
    }

    /// <summary>编辑器里点了「投送」。</summary>
    internal event Action<ProjectionSnapshot>? ProjectionRequested;

    /// <summary>倒计时设定页上点了「开始倒计时」。</summary>
    internal event Action<CountdownPlan>? CountdownRequested;

    /// <summary>点了「全屏时钟」卡片：它没有自己的页面。</summary>
    internal event Action? ClockRequested;

    /// <summary>回到编辑器接着改正在投送的内容。</summary>
    internal void Edit(ProjectionSnapshot snapshot)
    {
        OpenCard(ProjectionPage);
        ((ProjectionEditor)_pages[ProjectionPage]).Fill(snapshot);
    }

    /// <summary>投送关掉了：编辑器清空，回主页。</summary>
    internal void LeaveEditor()
    {
        if (_pages.GetValueOrDefault(ProjectionPage) is not ProjectionEditor editor) return;
        editor.ClearContent();
        if (_page == editor) GoHome();
    }

    internal void GoHome() => Layout.Selected = MainLayout.Home;

    /// <summary>停在这张主页卡片的页面上就回主页。</summary>
    internal void Leave(string card)
    {
        if (_pages.GetValueOrDefault(card) is { } page && page == _page) GoHome();
    }

    private const string ProjectionPage = "全屏投送", CountdownPage = "考试倒计时", ClockCard = "全屏时钟", BroadcastPageName = "定时播报", AutoPageName = "自动任务", ShutdownPageName = "定时关机";

    /// <summary>从主页卡片进来的页面不属于侧边栏的哪一项，都不选；点「主页」就回去。</summary>
    internal void OpenCard(string card)
    {
        if (card == ClockCard)
        {
            ClockRequested?.Invoke();
            return;
        }
        Layout.Selected = null;
        Show(card);
    }

    private void Show(string name)
    {
        if (_page is not null && _pages.GetValueOrDefault(name) == _page) return;
        var kind = name switch
        {
            MainLayout.Home => typeof(HomePage),
            MainLayout.Store => typeof(StorePage),
            MainLayout.Settings => typeof(SettingsPage),
            MainLayout.Credits => typeof(CreditsPage),
            ProjectionPage => typeof(ProjectionEditor),
            CountdownPage => typeof(CountdownEditor),
            BroadcastPageName => typeof(BroadcastPage),
            AutoPageName => typeof(HomeCardTaskPage),
            ShutdownPageName => typeof(ShutdownPage),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };
        (_page as StorePage)?.Search(""); // 搜索框要清空了；它清空的事件晚到，那时已经在别的页面上
        _host.Go(kind, null, _page is null ? null : new DrillInNavigationTransitionInfo());
        _page = (Page)_host.Content;
        if (_pages.TryAdd(name, _page)) Connect(_page);
        SearchBox.Text = "";
        SearchBox.ItemsSource = null;
        SearchBox.Visibility = _page is StorePage or SettingsPage ? Visibility.Visible : Visibility.Collapsed;
        SearchBox.PlaceholderText = _page is SettingsPage ? "搜索设置" : "搜索应用";
        ShowBack();
        PlaceSearchBox();
        NotifyShown();
    }

    /// <summary>从主页卡片进来的页面，和应用下载、设置里面的几级，都比侧边栏那几页低，能返回。</summary>
    private void ShowBack()
    {
        Layout.Back.Visibility = Layout.Selected is null || _page is ILeveled { IsInside: true } ? Visibility.Visible : Visibility.Collapsed;
        Layout.Back.IsEnabled = _page is not ProjectionEditor { IsOrganizing: true };
    }

    /// <summary>回到上一级。</summary>
    private async void GoBack()
    {
        if (IsAsking) return;
        if (_page is ILeveled { IsInside: true } levels) levels.GoUp();
        else if (_page is not ProjectionEditor editor || await editor.Discard()) GoHome();
    }

    /// <summary>页面第一次打开时建好了，接上它要外面做的事。</summary>
    private void Connect(Page page)
    {
        switch (page)
        {
            case HomePage home:
                home.Opened += OpenCard;
                break;
            case StorePage store:
                store.SearchCleared += () => SearchBox.Text = "";
                store.LevelChanged += ShowBack;
                break;
            case SettingsPage settings:
                settings.Noticed += Notify;
                settings.LevelChanged += ShowBack;
                settings.LevelChanged += TellUpdate; // 走到更新卡片那里，提示就重复了
                break;
            case ProjectionEditor editor:
                editor.Submitted += snapshot => ProjectionRequested?.Invoke(snapshot);
                editor.Hinted += (title, hint, seconds) => Notify(InfoBarSeverity.Warning, title, hint, seconds);
                editor.ConversionFailed += problem => Tell("整理失败", problem);
                editor.OrganizingChanged += ShowBack;
                break;
            case CountdownEditor countdown:
                countdown.Submitted += plan => CountdownRequested?.Invoke(plan);
                break;
            case ITaskPage tasks:
                tasks.Noticed += Notify;
                break;
        }
    }

    private void NotifyShown()
    {
        (_page as SettingsPage)?.NotifyShown();
        (_page as StorePage)?.NotifyShown();
        (_page as ProjectionEditor)?.NotifyShown();
        (_page as ITaskPage)?.NotifyShown();
        TellUpdate();
        TellLostName();
    }

    // ---- 标题栏里的搜索框 ----

    private void PlaceSearchBox()
    {
        var (width, title) = (Layout.ActualWidth, Layout.TitleArea.ActualWidth); // 有返回按钮时标题从它右边开始
        SearchBox.Width = Math.Clamp(width - 300, 200, 360);
        Layout.TitleWidth = SearchBox.Visibility == Visibility.Visible ? Math.Max(0, title - (width + SearchBox.Width) / 2 - 60) : double.PositiveInfinity;
    }

    private RectInt32 _hole;

    /// <summary>标题栏里输入框那一块交还给输入框，不然点它是拖窗口。</summary>
    private void LetSearchBoxThrough(object? sender, object e)
    {
        if (SearchBox.XamlRoot is not { } root) return;
        var hole = default(RectInt32);
        if (SearchBox.Visibility == Visibility.Visible)
        {
            var area = SearchBox.TransformToVisual(null).TransformBounds(new(0, 0, SearchBox.ActualWidth, SearchBox.ActualHeight + 8)); // 连着下面那一条：建议列表从那里开始
            var scale = root.RasterizationScale;
            hole = new((int)(area.X * scale), (int)(area.Y * scale), (int)(area.Width * scale), (int)(area.Height * scale));
        }
        if (hole == _hole) return;
        _hole = hole;
        InputNonClientPointerSource.GetForWindowId(AppWindow.Id).SetRegionRects(NonClientRegionKind.Passthrough, hole.Width > 0 ? [hole] : []);
    }

    private void OnSearch(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs e)
    {
        if (_page is StorePage store) store.Search(SearchBox.Text);
        else if (_page is SettingsPage settings && e.Reason == AutoSuggestionBoxTextChangeReason.UserInput) SearchBox.ItemsSource = settings.Suggest(SearchBox.Text);
    }

    /// <summary>点了一条 Setting Suggestion；只按回车就去第一条。</summary>
    private void OnSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs e)
    {
        if (_page is not SettingsPage settings || !settings.Reveal(e.ChosenSuggestion as string)) return;
        SearchBox.Text = "";
        SearchBox.ItemsSource = null;
    }

    /// <summary>右下角的一条提示，过几秒自己收起。</summary>
    internal void Notify(InfoBarSeverity severity, string title, string message, int seconds = 5) => Notify(severity, title, message, seconds, null);

    /// <param name="button">提示里的按钮。</param>
    internal async void Notify(InfoBarSeverity severity, string title, string message, int seconds, Button? button)
    {
        var bar = new InfoBar { Severity = severity, Title = title, Message = message, ActionButton = button, IsOpen = true };
        Post(bar);
        await _uncovered.Task; // 启动屏还盖着时不算时间：慢的电脑上等它收起，提示已经没了
        Ticker.After(TimeSpan.FromSeconds(seconds), () => bar.IsOpen = false);
    }

    /// <summary>在右下角放一条提示，收起了就拿掉。新的摞在上面，已经在的不挪：不然手指正要点的按钮会换成别的。</summary>
    private void Post(InfoBar bar)
    {
        bar.Closed += (_, _) => Notices.Children.Remove(bar);
        Notices.Children.Insert(0, bar);
    }

    /// <summary>侧边栏上的点：应用市场里装着的有更新，电教猫自己有新版本。</summary>
    private void MarkUpdates()
    {
        Layout.Mark(MainLayout.Store, _services.Store.HasUpdates);
        Layout.Mark(MainLayout.Settings, _services.Updates.Release is not null);
    }

    private InfoBar? _update;

    /// <summary>更新有了进展就提示一句，要动手的都去「关于」做，那里看得到进度；人正看着那里的更新卡片时不说，藏在托盘里时等打开再说。</summary>
    private void TellUpdate()
    {
        var updates = _services.Updates;
        if (_page is SettingsPage { ShowsUpdate: true } || updates.Step is UpdateStep.Downloading or UpdateStep.Installing) CloseUpdate(); // 说的已经过时了
        if (!AppWindow.IsVisible || !updates.TakeNews() || _page is SettingsPage { ShowsUpdate: true }) return;
        CloseUpdate();
        var (version, isNew) = (updates.Release!.Version, updates.Step == UpdateStep.Available && updates.Problem.Length == 0);
        var (severity, title, text, action, act) = (updates.Step, updates.Problem) switch
        {
            (UpdateStep.Ready, _) => (InfoBarSeverity.Success, $"{version} 已准备好", "更新时会重启电教猫。", "立即更新", updates.Install),
            (_, "") => (InfoBarSeverity.Informational, $"检测到新版本: v{version}", "请及时下载更新以体验最新功能", "下载更新", updates.Download),
            var (_, problem) => (InfoBarSeverity.Error, $"{version} 没能下载", problem, "重试", (Func<Task>)updates.Download),
        };
        var yes = new Button { Content = action, Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        yes.Click += (_, _) => Go();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new(0, 4, 0, 12), Children = { yes } };
        if (!isNew)
        {
            var look = new Button { Content = "查看" };
            look.Click += (_, _) => OpenUpdate();
            buttons.Children.Add(look);
        }
        else if (UpdateNotes.Has(updates.Release))
        {
            var notes = new Button { Content = "更新日志" };
            notes.Click += async (_, _) =>
            {
                if (await UpdateNotes.Show(Root, _services)) Go();
            };
            buttons.Children.Add(notes);
        }
        // 等人来点，不自己收起。
        var bar = _update = new() { Severity = severity, Title = title, Message = text, IsOpen = true, Content = buttons };
        Post(bar);

        void Go()
        {
            OpenUpdate();
            _ = act();
        }
    }

    private void CloseUpdate()
    {
        if (_update is not null) _update.IsOpen = false;
        _update = null;
    }

    private void OpenUpdate()
    {
        Layout.Selected = MainLayout.Settings;
        (_page as SettingsPage)?.OpenUpdate();
        CloseUpdate();
    }

    private bool _hasToldLostName;

    /// <summary>更新或重装换掉了程序文件，伪装产品名没了：等人来点，不自己重启。</summary>
    private void TellLostName()
    {
        var block = _services.AntiPopupBlock;
        if (_hasToldLostName || !AppWindow.IsVisible || !block.IsNameLost) return;
        _hasToldLostName = true;
        var restore = new Button { Content = "立即恢复" };
        var bar = new InfoBar { Severity = InfoBarSeverity.Warning, Title = AntiPopupBlock.Title, Message = "更新或重装后，反弹窗拦截需要重启一次才能恢复。", ActionButton = restore, IsOpen = true };
        bar.Closed += (_, _) => block.DismissLostName();
        restore.Click += (_, _) =>
        {
            bar.IsOpen = false;
            if (block.Restore() is { } problem) Notify(InfoBarSeverity.Error, AntiPopupBlock.Title, problem);
        };
        Post(bar);
    }

    private RelocationToast? _relocation;

    /// <summary>搬应用的进度从开始到完成或失败都在同一张卡片上。</summary>
    private void OnRelocation(RelocationNotice notice)
    {
        if (_relocation is null)
        {
            var toast = _relocation = new();
            toast.Bar.Closed += (_, _) =>
            {
                if (_relocation == toast) _relocation = null;
            };
            Post(toast.Bar);
        }
        _relocation.Show(notice);
        if (notice.Step == RelocationStep.Succeeded) _relocation = null; // 它自己收起；马上又搬一次的话另起一张
    }

    /// <summary>问一句；已经有对话框开着时不问，当作没答应。</summary>
    internal async Task<bool> Ask(string title, string text, string yes)
    {
        await Ready();
        return !IsAsking && await Dialogs.Ask(Root, title, text, yes);
    }

    /// <summary>要看过才算的消息；已经有对话框开着时改成提示。</summary>
    private async void Tell(string title, string text)
    {
        await Ready();
        if (IsAsking) Notify(InfoBarSeverity.Error, title, text, 10);
        else await Dialogs.Tell(Root, title, text);
    }

    /// <summary>刚建的窗口要等界面装上去，才开得了对话框。</summary>
    private Task Ready()
    {
        if (Root.IsLoaded) return Task.CompletedTask;
        var ready = new TaskCompletionSource();
        Root.Loaded += (_, _) => ready.TrySetResult();
        return ready.Task;
    }

    private bool IsAsking => Dialogs.IsOpen(Root.XamlRoot);

    internal void HideToTray()
    {
        Remember();
        AppWindow.Hide();
    }

    private bool _isStarted;
    private readonly TaskCompletionSource _uncovered = new(); // 启动屏收起了

    /// <summary>显示并带到最前面。</summary>
    public void Open()
    {
        if (!_isStarted) Start();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        AppWindow.Show();
        Activate();
        AppWindow.MoveInZOrderAtTop();
        NotifyShown();
    }

    /// <summary>第一次打开：先让人看见启动屏，再建主页，建好了启动屏淡出。慢的电脑上建主页要一两秒。</summary>
    private async void Start()
    {
        _isStarted = true;
        var window = WindowNative.GetWindowHandle(this);
        WindowCloak.Set(window, true); // 启动屏自己画出来以前，窗口是一片白
        await Task.WhenAny(Covered(), Task.Delay(5000)); // 不管怎样都要让人看见；慢的电脑画出来要一秒多，等短了露出来的是没有图标的空窗口
        WindowCloak.Set(window, false);
        await Drawn();
        if (Content is null) return; // 还没打开完就退出了
        if (_page is null) GoHome(); // 已经被带去别的页面了（回到编辑器改投送的内容）就不回主页
        if (!_page!.IsLoaded)
        {
            var loaded = new TaskCompletionSource();
            _page.Loaded += (_, _) => loaded.TrySetResult();
            await Task.WhenAny(loaded.Task, Task.Delay(5000));
        }
        await Drawn();
        if (Content is null) return;
        Splash.Opacity = 0;
        Ticker.After(TimeSpan.FromMilliseconds(200), () =>
        {
            Splash.Visibility = Visibility.Collapsed;
            _uncovered.SetResult();
        });

        async Task Covered()
        {
            await Ready();
            await Splash.Seen;
            await Drawn();
        }

        static async Task Drawn()
        {
            for (var i = 0; i < 2; i++) await Ticker.NextFrame(); // 第二次要画的时候，第一帧已经交出去了
        }
    }

    /// <summary>藏着的时候可以整个关掉，下次打开再建：没有开着的对话框，没在搬应用，页面也都说不会丢东西。</summary>
    internal bool CanRelease => !AppWindow.IsVisible && VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot).Count == 0 && _services.Relocation.Location.State == LocationState.Idle && _pages.Values.All(p => p is IReleasable { CanRelease: true });

    /// <summary>程序别的部分都停了，窗口留着显示进度：页面先存好该存的，关闭按钮不管用。</summary>
    internal void Hold()
    {
        Remember();
        AppWindow.Closing -= OnClosing;
        AppWindow.Closing += (_, e) => e.Cancel = true;
        LetGoOfServices();
    }

    private void LetGoOfServices()
    {
        _bindings.Dispose();
        _services.Relocation.Noticed -= OnRelocation;
        _services.Updates.Changed -= TellUpdate;
        _services.Updates.Changed -= MarkUpdates;
        _services.Store.Changed -= MarkUpdates;
        foreach (var page in _pages.Values) (page as IDisposable)?.Dispose();
    }

    public void CloseForGood()
    {
        if (AppWindow.IsVisible) Remember();
        AppWindow.Closing -= OnClosing; // 不断开的话它一直拿着这个窗口，关了也放不掉
        SearchBox.LayoutUpdated -= LetSearchBoxThrough; // 别的窗口排版时也会报到这里，窗口关了就没有标题栏可改了
        LetGoOfServices();
        foreach (var page in _pages.Values) Memory.LetGo(page);
        _host.Content = null;
        SystemBackdrop = null;
        // 拆空了再关：窗口对象有时要晚一轮才放掉，页面和图片不用陪着它。
        SetTitleBar(null);
        Content = null;
        _pages.Clear();
        _page = null;
        Close();
        _icon.Dispose();
        Memory.LetGo(this);
    }
}

/// <summary>里面还分级的页面：不在最上面一级时能返回。</summary>
internal interface ILeveled
{
    bool IsInside { get; }
    event Action? LevelChanged;
    void GoUp();
}

/// <summary>弹一条提示，几秒后收起。</summary>
public delegate void Notice(InfoBarSeverity severity, string title, string message, int seconds = 5);
