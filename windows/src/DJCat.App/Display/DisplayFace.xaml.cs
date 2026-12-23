using DJCat.App.Shell;
using DJCat.Core.Display;
using DJCat.Core.Home;
using DJCat.Core.Settings;
using DJCat.Core.Theming;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace DJCat.App.Display;

/// <summary>Display Window 的一张面：背景、正文、Corner Button 和窗口化时的细边。全屏和窗口化各是一张，切换时两张交叉淡入。</summary>
public sealed partial class DisplayFace : UserControl
{
    private readonly bool _windowed, _atLeft;

    /// <param name="alwaysBlack">没选背景时一律黑底，否则跟随深浅主题。</param>
    internal DisplayFace(bool windowed, UIElement body, DisplaySettings settings, bool alwaysBlack)
    {
        InitializeComponent();
        _windowed = windowed;
        Body.Content = body;
        if (alwaysBlack) (RequestedTheme, Base.Background) = (ElementTheme.Dark, new SolidColorBrush(Microsoft.UI.Colors.Black)); // 黑底上的按钮也用深色的样子
        Backdrop.Background = Chosen(settings);
        Edge.Visibility = windowed ? Visibility.Visible : Visibility.Collapsed;
        Edge.CornerRadius = Base.CornerRadius = Backdrop.CornerRadius = new(windowed ? CardLayout.CornerRadius : 0);
        _atLeft = settings.ActionButtonPosition.Value == ButtonCorner.Left;
        Buttons.HorizontalAlignment = _atLeft ? HorizontalAlignment.Left : HorizontalAlignment.Right;
    }

    /// <summary>最后加的总在最靠角落的位置，所以关闭最后加。</summary>
    /// <param name="name">图标在 <see cref="IconLibrary"/> 里的名字。</param>
    internal Button AddButton(string name, string text, Action click, CloseButtonColors? colors = null)
    {
        var icon = new FontIcon { Glyph = IconLibrary.Glyph(name), Style = (Style)Application.Current.Resources["LibraryIconStyle"], FontSize = 20 };
        var button = new Button
        {
            Width = _windowed ? 50 : 80, Height = _windowed ? 40 : 65, Padding = new(0), CornerRadius = new(8),
            Content = _windowed ? icon : new StackPanel { Spacing = 6, Children = { icon, new TextBlock { Text = text, HorizontalAlignment = HorizontalAlignment.Center } } },
        };
        AutomationProperties.SetName(button, text);
        if (_windowed) ToolTipService.SetToolTip(button, text);
        if (colors is { } c)
        {
            button.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
            var foreground = new SolidColorBrush(c.Foreground.ToColor());
            Brush edge = new SolidColorBrush((c.Edge ?? default).ToColor());
            foreach (var (state, fill) in (ReadOnlySpan<(string, Argb)>)[("", c.Normal), ("PointerOver", c.Hover), ("Pressed", c.Pressed)])
            {
                button.Resources["AccentButtonBackground" + state] = new SolidColorBrush(fill.ToColor());
                button.Resources["AccentButtonForeground" + state] = foreground;
                button.Resources["AccentButtonBorderBrush" + state] = edge;
            }
        }
        button.Click += (_, _) => click();
        if (_atLeft) Buttons.Children.Insert(0, button);
        else Buttons.Children.Add(button);
        return button;
    }

    /// <summary>指针停在能缩放的边上时换成对应的箭头。</summary>
    internal Edges Cursor
    {
        set => ProtectedCursor = value switch
        {
            Edges.Left or Edges.Right => InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast),
            Edges.Top or Edges.Bottom => InputSystemCursor.Create(InputSystemCursorShape.SizeNorthSouth),
            Edges.Left | Edges.Top or Edges.Right | Edges.Bottom => InputSystemCursor.Create(InputSystemCursorShape.SizeNorthwestSoutheast),
            Edges.Right | Edges.Top or Edges.Left | Edges.Bottom => InputSystemCursor.Create(InputSystemCursorShape.SizeNortheastSouthwest),
            _ => null,
        };
    }

    /// <summary>设置里另选的背景；没选或图片不在了是 null，露出底色。</summary>
    private static Brush? Chosen(DisplaySettings settings) => settings.BackgroundMode.Value switch
    {
        BackgroundMode.Solid => new SolidColorBrush(settings.BackgroundColor.Value.ToColor()),
        BackgroundMode.Image when File.Exists(settings.BackgroundImagePath.Value) => new ImageBrush
        {
            ImageSource = new BitmapImage(new Uri(settings.BackgroundImagePath.Value)),
            Stretch = settings.BackgroundScale.Value == ImageScale.Stretch ? Stretch.Fill : Stretch.UniformToFill,
            AlignmentY = settings.BackgroundScale.Value switch { ImageScale.CoverTop => AlignmentY.Top, ImageScale.CoverBottom => AlignmentY.Bottom, _ => AlignmentY.Center },
        },
        _ => null,
    };
}
