using DJCat.App.Shell;
using DJCat.Core.Home;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DJCat.App.Home;

/// <summary>把卡片图标画出来。</summary>
internal static class CardFace
{
    // 前一个和 FontIcon 不写字体时用的一样；GitHub 的标志系统字体里没有，单独一个字的字体由 octicons 的 mark-github-16.svg 转成。
    private static readonly FontFamily SystemIcons = new("Segoe Fluent Icons,Segoe MDL2 Assets"), GitHubMark = new("ms-appx:///Assets/github.ttf#GitHub Mark");

    /// <param name="folder">自定义图片所在的文件夹；图片不在了就用默认图标。</param>
    public static FrameworkElement Icon(CardIcon icon, string folder, double size)
    {
        FrameworkElement face = icon.PathIn(folder) is { } path && File.Exists(path)
            ? new Image { Source = ImageFile.Load(path, size), Width = size, Height = size, Stretch = Stretch.Uniform }
            : Glyph(icon.Name, size);
        AutomationProperties.SetAccessibilityView(face, AccessibilityView.Raw);
        return face;
    }

    public static FontIcon Glyph(string name, double size) => new() { Glyph = IconLibrary.Glyph(name), FontFamily = FontOf(name), FontSize = size };

    public static FontFamily FontOf(string name) => name == IconLibrary.GitHub ? GitHubMark : SystemIcons;

    /// <summary>按钮里图标在前、文字在后。</summary>
    public static StackPanel Labeled(string icon, string text) => new() { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Glyph(icon, 16), new TextBlock { Text = text } } };

    public static Button Button(string icon, string text)
    {
        var button = new Button { Content = Labeled(icon, text) };
        AutomationProperties.SetName(button, text);
        return button;
    }
}
