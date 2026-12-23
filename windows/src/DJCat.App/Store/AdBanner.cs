using DJCat.App.Shell;
using DJCat.Core.AppStore;
using DJCat.Platform;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace DJCat.App.Store;

/// <summary>「全部应用」顶上的广告：可以左右滑，五秒自己换一条，鼠标指着或者看不见时停下。</summary>
public sealed partial class AdBanner : UserControl, IDisposable
{
    private readonly FlipView _pages = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), UseTouchAnimationsForAllNavigation = true };
    private readonly DispatcherQueueTimer _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
    private readonly Dictionary<Image, string> _pictures = [];
    private Advertisement[] _shown = [];
    private bool _isPointed;

    public AdBanner()
    {
        AutomationProperties.SetName(_pages, "推荐软件");
        Content = new Grid { CornerRadius = new(12), Children = { _pages } };
        (MaxWidth, Height, Visibility) = (1000, 190, Visibility.Collapsed);
        PointerEntered += (_, _) => _isPointed = true;
        PointerExited += (_, _) => _isPointed = false;
        PointerCanceled += (_, _) => _isPointed = false;
        _timer.Interval = TimeSpan.FromSeconds(5);
        _timer.Tick += (_, _) =>
        {
            if (!_isPointed && Bindings.IsVisible(this)) _pages.SelectedIndex = (_pages.SelectedIndex + 1) % _shown.Length;
        };
        // 自己翻过的重新数五秒，不然刚翻过去就被换走。
        _pages.SelectionChanged += (_, _) => { if (_timer.IsRunning) _timer.Start(); };
    }

    /// <summary>点了「查看软件」，给出应用的编号。</summary>
    internal event Action<int>? AppRequested;

    internal void Show(Advertisement[] advertisements, Func<string, string> cached)
    {
        if (!_shown.SequenceEqual(advertisements))
        {
            _shown = advertisements;
            _pictures.Clear();
            _pages.ItemsSource = null;
            _pages.ItemsSource = advertisements.Select(Page).ToArray();
            Visibility = advertisements.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (advertisements.Length > 1) _timer.Start();
            else _timer.Stop();
        }
        foreach (var (picture, address) in _pictures)
            if (picture.Source is null && cached(address) is { Length: > 0 } path) picture.Source = ImageFile.Load(path, MaxWidth);
    }

    private Grid Page(Advertisement ad)
    {
        var picture = new Image { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _pictures[picture] = ad.Image;
        // 压暗的一块跟着文字的高度走，白字总在暗处。
        var words = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Bottom, Padding = new(20, 56, 20, 12), Spacing = 4,
            Background = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1), GradientStops = { Stop(0, 0), Stop(0.2, 60), Stop(0.5, 150), Stop(1, 245) } },
            Children = { Line(ad.Title, "SubtitleTextBlockStyle", 1) },
        };
        if (ad.Description.Length > 0) words.Children.Add(Line(ad.Description, "BodyTextBlockStyle", 2));
        if (ad.App is not null || ad.Address is not null)
        {
            var button = new Button { Content = ad.App is null ? "打开网页" : "查看软件", Style = (Style)Application.Current.Resources["AccentButtonStyle"], Margin = new(0, 4, 0, 0) };
            button.Click += (_, _) =>
            {
                if (ad.App is { } app) AppRequested?.Invoke(app);
                else ActionRunner.Open(ad.Address!);
            };
            words.Children.Add(button);
        }
        return new() { Background = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"], Children = { picture, words } };

        static TextBlock Line(string text, string style, int lines) => new()
        {
            Text = text, Style = (Style)Application.Current.Resources[style], Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
            MaxLines = lines, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        static GradientStop Stop(double at, byte alpha) => new() { Offset = at, Color = Color.FromArgb(alpha, 0, 0, 0) };
    }

    public void Dispose() => _timer.Stop();
}
