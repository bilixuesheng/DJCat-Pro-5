using DJCat.App.Home;
using DJCat.App.Shell;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DJCat.App.Store;

/// <summary>应用图标，图还没下回来时是占位的图案。</summary>
internal static class StoreIcon
{
    /// <param name="path">缓存里的图片，没有是空的。</param>
    /// <param name="address">目录里写的网址；网址换了、新图还没下好时，接着显示眼下的。</param>
    public static void Show(ContentPresenter host, string path, string address, double size, double glyph)
    {
        if (Equals(host.Tag, path) && host.Content is not null) return;
        if (path.Length == 0 && host.Content is Image && address.Length > 0) return;
        host.Tag = path;
        host.Content = path.Length > 0
            ? new Image { Source = ImageFile.Load(path, size), Width = size, Height = size, Stretch = Stretch.Uniform }
            : CardFace.Glyph("APPLICATION", glyph);
    }
}
