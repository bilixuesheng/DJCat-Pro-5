using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace DJCat.App.Shell;

internal static class Visuals
{
    /// <summary>找系统控件模板里的一个部件，没显示出来过的控件里还没有。</summary>
    /// <param name="name">没写就是第一个这种控件。</param>
    public static T? Find<T>(DependencyObject parent, string? name = null) where T : FrameworkElement
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found && (name is null || found.Name == name)) return found;
            if (Find<T>(child, name) is { } inside) return inside;
        }
        return null;
    }
}
