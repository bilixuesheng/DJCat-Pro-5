using DJCat.Core.Home;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace DJCat.App.Home;

/// <summary>把卡片图标画出来。</summary>
internal static class CardFace
{
    /// <param name="folder">自定义图片所在的文件夹；图片不在了就用默认图标。</param>
    public static FrameworkElement Icon(CardIcon icon, string folder, double size)
    {
        FrameworkElement face = icon.PathIn(folder) is { } path && File.Exists(path)
            ? new Image { Source = new BitmapImage(new Uri(path)) { DecodePixelType = DecodePixelType.Logical, DecodePixelWidth = (int)size }, Width = size, Height = size, Stretch = Stretch.Uniform }
            : Glyph(icon.Name, size);
        AutomationProperties.SetAccessibilityView(face, AccessibilityView.Raw);
        return face;
    }

    public static FontIcon Glyph(string name, double size) => new() { Style = (Style)Application.Current.Resources["LibraryIconStyle"], Glyph = IconLibrary.Glyph(name), FontSize = size };
}
