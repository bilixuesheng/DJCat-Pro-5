using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace DJCat.App.Shell;

internal static class ImageFile
{
    /// <summary>硬盘上的一张图片，只解码到显示用的大小；扩展名是 .svg 的按矢量图画。</summary>
    /// <param name="width">显示多宽，逻辑像素。</param>
    public static ImageSource Load(string path, double width) => Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase)
        ? new SvgImageSource(new Uri(path))
        : new BitmapImage(new Uri(path)) { DecodePixelType = DecodePixelType.Logical, DecodePixelWidth = (int)width };
}
