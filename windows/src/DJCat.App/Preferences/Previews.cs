using DJCat.App.Display;
using DJCat.App.Home;
using DJCat.App.Markdown;
using DJCat.App.Projection;
using DJCat.App.Shell;
using DJCat.App.Timers;
using DJCat.App.Tray;
using DJCat.Core.Projection;
using DJCat.Core.Settings;
using DJCat.Core.Theming;
using DJCat.Core.Tray;
using DJCat.Platform;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace DJCat.App.Preferences;

/// <summary>Setting Preview：把真的界面缩小了放在卡片上面，改了什么当场看得到。只能看，点不着，键盘和读屏软件也不进去。</summary>
internal static class Previews
{
    private static Size _window = new(800, 450); // 主窗口眼下多大，量到以前先按默认大小

    /// <summary>整个主窗口，和真的一样大小、一样的卡片，停在主页上。</summary>
    public static FrameworkElement MainWindow(Services services, Bindings bindings) => Card(Shrunk(Home(services, bindings), 248));

    /// <summary>软件图标出现的地方：启动屏、标题栏、任务栏，还有默认跟着它的托盘。</summary>
    public static FrameworkElement AppIcon(Services services, Bindings bindings)
    {
        var splash = new Splash();
        Follow(services, bindings, () => services.Icons.App, file => splash.Logo = file);
        var row = new Grid { ColumnDefinitions = { new(), new() } };
        foreach (var (window, caption) in ((FrameworkElement, string)[])[(Sized(new() { Children = { splash, CaptionButtons() } }, bindings), "启动时"), (Home(services, bindings), "运行时")])
        {
            var frame = Shrunk(window, 184);
            frame.Margin = new(row.Children.Count == 0 ? 16 : 8, 16, row.Children.Count == 0 ? 8 : 16, 0);
            var column = new StackPanel
            {
                Spacing = 6, Margin = new(0, 0, 0, 12),
                Children = { frame, new TextBlock { Text = caption, Style = (Style)Application.Current.Resources["CaptionTextStyle"], HorizontalAlignment = HorizontalAlignment.Center } },
            };
            Grid.SetColumn(column, row.Children.Count);
            row.Children.Add(column);
        }
        return Card(row, Taskbar(services, bindings));
    }

    private static Grid Home(Services services, Bindings bindings)
    {
        var home = new HomePage();
        bindings.OnDispose(() =>
        {
            home.Dispose();
            Memory.LetGo(home);
        });
        var layout = new MainLayout { Page = home, Selected = MainLayout.Home };
        layout.Follow(services.Settings.Personalization, bindings);
        Follow(services, bindings, () => services.Icons.App, file => layout.Logo = file);
        return Sized(new() { Children = { layout, CaptionButtons() } }, bindings);
    }

    /// <summary>跟着真的主窗口一样大。</summary>
    private static Grid Sized(Grid window, Bindings bindings)
    {
        XamlRoot? root = null;
        window.Loaded += (_, _) =>
        {
            if (root is not null) return; // 从别的页面回来也算一次
            root = window.XamlRoot;
            root.Changed += OnChanged;
            Fit();
        };
        bindings.OnDispose(() =>
        {
            if (root is not null) root.Changed -= OnChanged;
        });
        (window.Width, window.Height) = (_window.Width, _window.Height);
        return window;

        void OnChanged(XamlRoot sender, XamlRootChangedEventArgs e) => Fit();
        void Fit()
        {
            if (root!.Size is not { Width: > 0, Height: > 0 } size) return;
            _window = size;
            (window.Width, window.Height) = (size.Width, size.Height);
        }
    }

    /// <summary>屏幕右下角：开着的托盘菜单，和指着图标时出现的提示文字。</summary>
    public static FrameworkElement Tray(Services services, Bindings bindings)
    {
        var (settings, icons, cardIcons) = (services.Settings, services.Icons, services.Folder.HomeCardIcons);
        var text = new TextBlock { Style = (Style)Application.Current.Resources["CaptionTextStyle"], TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 200 };
        bindings.Follow(settings.Personalization.TrayTooltip, custom => text.Text = custom.Trim() is { Length: > 0 } tooltip ? tooltip : Program.Name);
        var tip = new Border { Style = (Style)Application.Current.Resources["PreviewTipStyle"], Child = text };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(16, 16, 8, 4) };
        Refresh();
        foreach (var on in (Setting<bool>[])[settings.Tray.ShowBroadcastAction, settings.Tray.ShowHomeCardTaskAction, settings.Tray.ShowShutdownAction, settings.Tray.HomeCardsInSubmenu,
            settings.Schedule.BroadcastTasksEnabled, settings.Schedule.HomeCardTasksEnabled, settings.Schedule.ShutdownTasksEnabled]) bindings.Watch(on, _ => Refresh());
        bindings.Watch(settings.Tray.HomeCardKeys, _ => Refresh());
        icons.Changed += Refresh;
        services.Board.Changed += Refresh;
        bindings.OnDispose(() =>
        {
            icons.Changed -= Refresh;
            services.Board.Changed -= Refresh;
        });
        return Card(row, Taskbar(services, bindings));

        void Refresh()
        {
            var rows = TrayRow.All(settings.Tray, settings.Schedule, services.Shortcuts);
            row.Children.Clear();
            row.Children.Add(tip);
            if (rows.OfType<TrayRow.Cards>().FirstOrDefault() is { } cards) row.Children.Add(Menu(cards.Shortcuts.Select(c => new TrayRow.Card(c))));
            row.Children.Add(Menu(rows));
        }

        MenuFlyoutPresenter Menu(IEnumerable<TrayRow> rows)
        {
            var menu = new MenuFlyoutPresenter { Style = (Style)Application.Current.Resources["PreviewMenuStyle"], VerticalAlignment = VerticalAlignment.Bottom };
            foreach (var item in TrayMenu.Items(rows, icons, cardIcons, null)) menu.Items.Add(item);
            return Quiet(menu);
        }
    }

    public static FrameworkElement Projection(Services services, Bindings bindings)
    {
        var s = services.Settings.Projection;
        return Display(services, bindings, s, alwaysBlack: false, [("EDIT", "编辑"), ("MINIMIZE", "最小化")], () => new ProjectionBody(
            s.Title.Value.Trim() is { Length: > 0 } title ? title : "投送标题", services.Settings.Personalization.ThemeColor, Lines()));

        // 正文画成长短不一的几道横条。
        static StackPanel Lines()
        {
            var lines = new StackPanel { Spacing = 28, Margin = new(0, 12, 0, 0) };
            foreach (var share in (double[])[0.92, 0.86, 0.94, 0.58])
                lines.Children.Add(new Grid
                {
                    ColumnDefinitions = { new() { Width = new(share, GridUnitType.Star) }, new() { Width = new(1 - share, GridUnitType.Star) } },
                    Children = { new Border { Style = (Style)Application.Current.Resources["PreviewLineStyle"] } },
                });
            return lines;
        }
    }

    public static FrameworkElement Countdown(Services services, Bindings bindings) =>
        Display(services, bindings, services.Settings.Countdown, alwaysBlack: true, [("SYNC", "重置")], () => new TimerBody(false) { Title = "考试倒计时", Time = "00:45:00" });

    public static FrameworkElement Clock(Services services, Bindings bindings) =>
        Display(services, bindings, services.Settings.Clock, alwaysBlack: true, [], () => new TimerBody(false) { Title = "当前时间", Time = services.Clock.Now.ToString("HH:mm:ss") });

    /// <summary>一扇全屏的展示窗口，按屏幕的长宽比画，图片背景裁到哪里才和真的一样。</summary>
    /// <param name="buttons">「窗口化」和「关闭」以外的 Corner Button。</param>
    private static FrameworkElement Display(Services services, Bindings bindings, DisplaySettings s, bool alwaysBlack, (string Icon, string Text)[] buttons, Func<UIElement> body)
    {
        const double height = 540; // 当作 540 高的屏幕画，缩小以后按钮还认得出
        var screen = DisplayArea.Primary.OuterBounds;
        var width = height * Math.Clamp((double)screen.Width / screen.Height, 1.25, 2.4);
        var picture = new Backdrop();
        var host = new Border { Width = width, Height = height };
        Refresh();
        bindings.Watch(s.BackgroundMode, _ => Refresh());
        bindings.Watch(s.BackgroundColor, _ => Refresh());
        bindings.Watch(s.BackgroundImagePath, _ => Refresh());
        bindings.Watch(s.BackgroundScale, _ => Refresh());
        return Card(Shrunk(host, 216));

        void Refresh()
        {
            var face = new DisplayFace(false, body(), s, picture, alwaysBlack) { Width = width, Height = height };
            foreach (var (icon, text) in buttons) face.AddButton(icon, text, () => { });
            face.AddButton("COPY", "窗口化", () => { });
            face.AddButton("CLOSE", "关闭", () => { }, CloseButtonColors.From(services.Settings.Personalization.ThemeColor));
            host.Child = Quiet(face);
        }
    }

    /// <summary>右上角三个按钮在真的窗口上是系统画的，这里补上。</summary>
    private static StackPanel CaptionButtons()
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        foreach (var glyph in "\uE921\uE922\uE8BB") buttons.Children.Add(new FontIcon { Glyph = glyph.ToString(), FontSize = 10, Width = 46, Height = 32 });
        return buttons;
    }

    private static Border Taskbar(Services services, Bindings bindings)
    {
        var isWindows11 = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);
        var (app, tray) = (new Image { Width = 24, Height = 24 }, new Image { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center });
        Follow(services, bindings, () => services.Icons.App, file => app.Source = ImageFile.Load(file, 24));
        Follow(services, bindings, () => services.Icons.Tray, file => tray.Source = ImageFile.Load(file, 16));
        var logo = new GeometryGroup();
        foreach (var (x, y) in ((int, int)[])[(0, 0), (9, 0), (0, 9), (9, 9)]) logo.Children.Add(new RectangleGeometry { Rect = new(x, y, 8, 8) });
        var start = new Microsoft.UI.Xaml.Shapes.Path { Data = logo, Fill = new SolidColorBrush(new Argb(0, 0x78, 0xD4).ToColor()), VerticalAlignment = VerticalAlignment.Center, Margin = new(11, 0, 11, 0) };
        var running = new Border { Style = (Style)Application.Current.Resources["PreviewRunningStyle"], Child = app };
        var now = DateTime.Now; // 任务栏上是系统的时间，不是校准过的
        var clock = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var text in (string[])[now.ToString("H:mm"), now.ToString("yyyy/M/d")]) clock.Children.Add(new TextBlock { Text = text, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right });
        return new Border
        {
            Style = (Style)Application.Current.Resources["PreviewTaskbarStyle"], Height = isWindows11 ? 48 : 40,
            Child = new Grid
            {
                Children =
                {
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = isWindows11 ? HorizontalAlignment.Center : HorizontalAlignment.Left, Children = { start, running } },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Right, Children = { new FontIcon { Glyph = "\uE70E", FontSize = 10 }, tray, clock } },
                },
            },
        };
    }

    /// <summary>跟着图标换；图片读不了时和真的一样退回默认的。</summary>
    private static void Follow(Services services, Bindings bindings, Func<string> wanted, Action<string> show) =>
        bindings.OnDispose(new LiveIcon(services.Icons, wanted, icon => show(icon.File)).Dispose);

    private static Border Shrunk(FrameworkElement content, double height)
    {
        var frame = Framed(new Viewbox { MaxHeight = height, Child = content });
        frame.Margin = new(16);
        return frame;
    }

    private static Border Framed(FrameworkElement content) => new() { Style = (Style)Application.Current.Resources["PreviewFrameStyle"], Child = content };

    private static Border Card(params FrameworkElement[] parts)
    {
        var column = new StackPanel();
        foreach (var part in parts) column.Children.Add(part);
        return Quiet(new Border { Style = (Style)Application.Current.Resources["CardPlateStyle"], Margin = new(0, 0, 0, 8), IsHitTestVisible = false, Child = column });
    }

    /// <summary>键盘和读屏软件都跳过它里面的每一样。</summary>
    private static T Quiet<T>(T content) where T : FrameworkElement
    {
        content.Loaded += (_, _) => Hush(content);
        return content;

        static void Hush(DependencyObject e)
        {
            AutomationProperties.SetAccessibilityView(e, AccessibilityView.Raw);
            if (e is Control control) control.IsTabStop = false;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(e); i++) Hush(VisualTreeHelper.GetChild(e, i));
        }
    }
}
