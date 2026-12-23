using DJCat.App.Home;
using DJCat.App.Preferences;
using DJCat.App.Projection;
using DJCat.Core.Home;
using DJCat.Core.Projection;
using DJCat.Core.Settings;
using DJCat.Platform;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace DJCat.App.Shell;

public sealed partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Setting<string> _geometry;
    private readonly HomeBoard _board;
    private readonly CardRunner _runner;
    private readonly string _icons;
    private readonly Dictionary<string, UIElement> _pages = []; // 第一次打开时才建，之后留着
    private UIElement? _page;
    private bool _closing;

    internal MainWindow(AppSettings settings, Theme theme, HomeBoard board, CardRunner runner, string icons)
    {
        (_settings, _geometry, _board, _runner, _icons) = (settings, settings.Software.Geometry, board, runner, icons);
        InitializeComponent();
        var pages = ElementCompositionPreview.GetElementVisual(PageHost);
        pages.Clip = pages.Compositor.CreateInsetClip(); // 推移的页面不画到侧边栏上
        (HomeIcon.Glyph, SettingsIcon.Glyph) = (IconLibrary.Glyph("HOME"), IconLibrary.Glyph("SETTING"));
        HomeItem.IsChecked = true;
        Place();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleArea);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "logo.ico"));
        theme.Follow(Root);
        settings.Personalization.WindowTitle.Follow(text => Title = TitleText.Text = text.Trim() is { Length: > 0 } custom ? custom : Program.Name);
        settings.Personalization.BackgroundEffect.Follow(effect =>
        {
            SystemBackdrop = effect switch
            {
                BackgroundEffect.Mica when MicaController.IsSupported() => new MicaBackdrop(),
                BackgroundEffect.MicaAlt when MicaController.IsSupported() => new MicaBackdrop { Kind = MicaKind.BaseAlt },
                BackgroundEffect.Acrylic or BackgroundEffect.Aero when DesktopAcrylicController.IsSupported() => new DesktopAcrylicBackdrop(),
                _ => null,
            };
            Backplate.Visibility = SystemBackdrop is null ? Visibility.Visible : Visibility.Collapsed;
        });
        Root.ActualThemeChanged += (_, _) => TintCaptionButtons();
        TintCaptionButtons();
        AppWindow.Closing += (_, e) =>
        {
            if (_closing) return;
            e.Cancel = true; // 关闭只是藏起来
            HideToTray();
        };
    }

    /// <summary>回到上次的位置；上次的屏幕不在了就在主屏幕正中。设置里存的是逻辑像素，与 Pro 5 相同。</summary>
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
        if (AppWindow.Presenter is OverlappedPresenter presenter) (presenter.PreferredMinimumWidth, presenter.PreferredMinimumHeight) = ((int)(700 * scale), (int)(400 * scale));
        var area = screen.WorkArea;
        int width = Math.Min((int)(size.Width * scale), area.Width), height = Math.Min((int)(size.Height * scale), area.Height);
        AppWindow.MoveAndResize(at is { } p
            ? new((int)(p.X * scale), (int)(p.Y * scale), width, height)
            : new(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
    }

    /// <summary>右上角的系统按钮默认跟系统的深浅，这里跟软件的。</summary>
    private void TintCaptionButtons() =>
        AppWindow.TitleBar.PreferredTheme = Root.ActualTheme == ElementTheme.Dark ? TitleBarTheme.Dark : TitleBarTheme.Light;

    private void Remember()
    {
        if (AppWindow.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Restored }) return;
        var scale = Root.XamlRoot.RasterizationScale;
        int Logical(int pixels) => (int)Math.Round(pixels / scale);
        _geometry.Value = $"{Logical(AppWindow.Position.X)},{Logical(AppWindow.Position.Y)},{Logical(AppWindow.Size.Width)},{Logical(AppWindow.Size.Height)}";
    }

    /// <summary>编辑器里点了「投送」。</summary>
    internal event Action<ProjectionSnapshot>? ProjectionRequested;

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
        if (_page == editor) HomeItem.IsChecked = true;
    }

    private const string HomePageName = "主页", SettingsPageName = "设置", ProjectionPage = "全屏投送";

    private void OnRailItem(object sender, RoutedEventArgs e) => Show(ReferenceEquals(sender, HomeItem) ? HomePageName : SettingsPageName);

    /// <summary>从主页卡片进来的页面不属于侧边栏的哪一项，两项都不选；点「主页」就回去。</summary>
    private void OpenCard(string card)
    {
        HomeItem.IsChecked = false;
        Show(card);
    }

    private void Show(string name)
    {
        if (!_pages.TryGetValue(name, out var page)) PageHost.Children.Add(_pages[name] = page = CreatePage(name));
        if (_page == page) return;
        if (_page is { } old) Motion.Drill(old, page);
        _page = page;
    }

    private UIElement CreatePage(string name)
    {
        switch (name)
        {
            case HomePageName:
                var home = new HomePage(_settings.Banner, _board, _runner, _icons);
                home.Opened += OpenCard;
                return home;
            case SettingsPageName:
                return new SettingsPage(SettingTree.Build(_settings));
            case ProjectionPage:
                var editor = new ProjectionEditor(_settings.Projection);
                editor.Submitted += snapshot => ProjectionRequested?.Invoke(snapshot);
                editor.Left += () => HomeItem.IsChecked = true;
                return editor;
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, null);
        }
    }

    /// <summary>右下角的一条提示，过几秒自己收起。</summary>
    internal void Notify(InfoBarSeverity severity, string title, string message, int seconds = 5)
    {
        var bar = new InfoBar { Severity = severity, Title = title, Message = message, IsOpen = true };
        bar.Closed += (_, _) => Notices.Children.Remove(bar);
        Notices.Children.Add(bar);
        var timer = DispatcherQueue.CreateTimer();
        (timer.Interval, timer.IsRepeating) = (TimeSpan.FromSeconds(seconds), false);
        timer.Tick += (_, _) => bar.IsOpen = false;
        timer.Start();
    }

    internal void HideToTray()
    {
        Remember();
        AppWindow.Hide();
    }

    /// <summary>显示并带到最前面。</summary>
    public void Open()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        AppWindow.Show();
        Activate();
        AppWindow.MoveInZOrderAtTop();
    }

    public void CloseForGood()
    {
        if (AppWindow.IsVisible) Remember();
        _closing = true;
        Close();
    }
}
