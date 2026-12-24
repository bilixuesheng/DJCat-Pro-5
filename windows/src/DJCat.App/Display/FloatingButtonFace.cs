using DJCat.App.Shell;
using DJCat.Core.Display;
using DJCat.Core.Home;
using DJCat.Core.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DJCat.App.Display;

/// <summary>Floating Button 的面。底色远大于按钮本身，形变途中铺满整张卡片，平时由卡片裁成圆的。</summary>
internal sealed partial class FloatingButtonFace : UserControl
{
    private readonly SolidColorBrush _fill;
    private readonly CloseButtonColors _colors;

    public FloatingButtonFace(CloseButtonColors colors)
    {
        (_colors, _fill) = (colors, new(colors.Normal.ToColor()));
        Width = Height = CardLayout.ButtonSize;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        Content = new Grid
        {
            Children =
            {
                new Border { Background = _fill, Margin = new(-10000) },
                new FontIcon { Glyph = IconLibrary.Glyph("FULL_SCREEN"), Style = (Style)Application.Current.Resources["LibraryIconStyle"], FontSize = 24, Foreground = new SolidColorBrush(colors.Foreground.ToColor()) },
            },
        };
        AutomationProperties.SetName(this, "恢复");
    }

    public bool Pressed { set => _fill.Color = (value ? _colors.Pressed : _colors.Normal).ToColor(); }
}
