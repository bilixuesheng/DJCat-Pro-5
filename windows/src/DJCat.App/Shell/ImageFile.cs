using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace DJCat.App.Shell;

internal static class ImageFile
{
    /// <summary>最大的屏幕有多大，物理像素。背景图不用解得比它更大。</summary>
    public static (int Width, int Height) LargestScreen
    {
        get
        {
            var (width, height) = (0, 0);
            var screens = DisplayArea.FindAll();
            for (var i = 0; i < screens.Count; i++) (width, height) = (Math.Max(width, screens[i].OuterBounds.Width), Math.Max(height, screens[i].OuterBounds.Height)); // 用 foreach 会报类型不对
            return (width, height);
        }
    }

    /// <summary>硬盘上的一张图片，只解码到显示用的大小；扩展名是 .svg 的按矢量图画。</summary>
    /// <param name="width">显示多宽，逻辑像素。</param>
    public static ImageSource Load(string path, double width) => Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase)
        ? new SvgImageSource(new Uri(path))
        : new BitmapImage(new Uri(path)) { DecodePixelType = DecodePixelType.Logical, DecodePixelWidth = (int)width };
}
