using DJCat.App.Shell;
using DJCat.Core.AppStore;
using DJCat.Platform;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace DJCat.App.Store;

/// <summary>「推荐」顶上的广告，窗口越宽越高：可以左右滑，五秒自己换一条，鼠标指着或者看不见时停下。</summary>
public sealed partial class AdBanner : UserControl, IDisposable
{
    private readonly FlipView _pages = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), UseTouchAnimationsForAllNavigation = true };
    private static readonly TimeSpan Each = TimeSpan.FromSeconds(5);
    private readonly Ticker _timer;
    private readonly Dictionary<Image, string> _pictures = [];
    private Advertisement[] _shown = [];
    private bool _isPointed;

    public AdBanner()
    {
        AutomationProperties.SetName(_pages, "推荐软件");
        Content = new Grid { CornerRadius = new(10), Children = { _pages } };
        Visibility = Visibility.Collapsed;
        PointerEntered += (_, _) => _isPointed = true;
        PointerExited += (_, _) => _isPointed = false;
        PointerCanceled += (_, _) => _isPointed = false;
        _timer = new(() =>
        {
            if (!_isPointed && Bindings.IsVisible(this)) _pages.SelectedIndex = (_pages.SelectedIndex + 1) % _shown.Length;
        }, repeats: true);
        // 自己翻过的重新数五秒，不然刚翻过去就被换走。
        _pages.SelectionChanged += (_, _) => { if (_timer.IsRunning) _timer.Start(Each); };
    }

    /// <summary>点了「查看软件」，给出应用的编号。</summary>
    internal event Action<int>? AppRequested;

    protected override Size MeasureOverride(Size available)
    {
        var size = new Size(available.Width, Math.Clamp(available.Width * 0.19, 130, 300));
        base.MeasureOverride(size);
        return size;
    }

    internal void Show(Advertisement[] advertisements, Func<string, string> cached)
    {
        if (!_shown.SequenceEqual(advertisements))
        {
            _shown = advertisements;
            _pictures.Clear();
            _pages.ItemsSource = null;
            _pages.ItemsSource = advertisements.Select(Page).ToArray();
            Visibility = advertisements.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (advertisements.Length > 1) _timer.Start(Each);
            else _timer.Stop();
        }
        foreach (var (picture, address) in _pictures)
            if (picture.Source is null && cached(address) is { Length: > 0 } path) picture.Source = ImageFile.Load(path, 1200);
    }

    private Grid Page(Advertisement ad)
    {
        var picture = new Image { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _pictures[picture] = ad.Image;
        var words = new StackPanel { Children = { Line(ad.Title, "SubtitleTextStyle", 1) } };
        if (ad.Description.Length > 0) words.Children.Add(Line(ad.Description, "BodyTextStyle", 2));
        // 压暗的一块跟着文字的高度走，白字总在暗处。
        var shade = new Grid
        {
            VerticalAlignment = VerticalAlignment.Bottom, Padding = new(20, 36, 20, 14), ColumnSpacing = 16,
            ColumnDefinitions = { new(), new() { Width = GridLength.Auto } },
            Background = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1), GradientStops = { Stop(0, 0), Stop(0.35, 90), Stop(1, 215) } },
            Children = { words },
        };
        if (ad.App is not null || ad.Address is not null)
        {
            var button = new Button { Content = ad.App is null ? "打开网页" : "查看软件", Style = (Style)Application.Current.Resources["AccentButtonStyle"], VerticalAlignment = VerticalAlignment.Bottom };
            button.Click += (_, _) =>
            {
                if (ad.App is { } app) AppRequested?.Invoke(app);
                else ActionRunner.Open(ad.Address!);
            };
            Grid.SetColumn(button, 1);
            shade.Children.Add(button);
        }
        return new() { Style = (Style)Application.Current.Resources["AdStyle"], Children = { picture, shade } };

        static TextBlock Line(string text, string style, int lines) => new()
        {
            Text = text, Style = (Style)Application.Current.Resources[style], Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
            MaxLines = lines, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        static GradientStop Stop(double at, byte alpha) => new() { Offset = at, Color = Color.FromArgb(alpha, 0, 0, 0) };
    }

    public void Dispose() => _timer.Stop();
}
