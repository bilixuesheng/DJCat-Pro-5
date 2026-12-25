using DJCat.App.Shell;
using DJCat.Core.Home;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

namespace DJCat.App.Home;

/// <summary>把卡片图标画出来。</summary>
internal static class CardFace
{
    // GitHub 自己的 16 像素 octicon，系统的图标字体里没有它。
    private const string GitHubMark = "M6.766 11.328c-2.063-.25-3.516-1.734-3.516-3.656 0-.781.281-1.625.75-2.188-.203-.515-.172-1.609.063-2.062.625-.078 1.468.25 1.968.703.594-.187 1.219-.281 1.985-.281.765 0 1.39.094 1.953.265.484-.437 1.344-.765 1.969-.687.218.422.25 1.515.046 2.047.5.593.766 1.39.766 2.203 0 1.922-1.453 3.375-3.547 3.64.531.344.89 1.094.89 1.954v1.625c0 .468.391.734.86.547C13.781 14.359 16 11.53 16 8.03 16 3.61 12.406 0 7.984 0 3.563 0 0 3.61 0 8.031a7.88 7.88 0 0 0 5.172 7.422c.422.156.828-.125.828-.547v-1.25c-.219.094-.5.156-.75.156-1.031 0-1.64-.562-2.078-1.609-.172-.422-.36-.672-.719-.719-.187-.015-.25-.093-.25-.187 0-.188.313-.328.625-.328.453 0 .844.281 1.25.86.313.452.64.655 1.031.655s.641-.14 1-.5c.266-.265.47-.5.657-.656";

    /// <param name="folder">自定义图片所在的文件夹；图片不在了就用默认图标。</param>
    public static FrameworkElement Icon(CardIcon icon, string folder, double size)
    {
        FrameworkElement face = icon.PathIn(folder) is { } path && File.Exists(path)
            ? new Image { Source = ImageFile.Load(path, size), Width = size, Height = size, Stretch = Stretch.Uniform }
            : Glyph(icon.Name, size);
        AutomationProperties.SetAccessibilityView(face, AccessibilityView.Raw);
        return face;
    }

    public static IconElement Glyph(string name, double size)
    {
        if (name != "GITHUB") return new FontIcon { Glyph = IconLibrary.Glyph(name), FontSize = size };
        var shape = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), GitHubMark);
        shape.Transform = new ScaleTransform { ScaleX = size / 16, ScaleY = size / 16 };
        return new PathIcon { Data = shape, Width = size, Height = size };
    }

    /// <summary>按钮里图标在前、文字在后。</summary>
    public static StackPanel Labeled(string icon, string text) => new() { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Glyph(icon, 16), new TextBlock { Text = text } } };

    public static Button Button(string icon, string text)
    {
        var button = new Button { Content = Labeled(icon, text) };
        AutomationProperties.SetName(button, text);
        return button;
    }
}
