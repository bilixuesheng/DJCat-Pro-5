using DJCat.App.Shell;
using DJCat.Core.Diagnostics;
using DJCat.Platform;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace DJCat.App.Display;

/// <summary>展示窗口另选的背景图。一扇窗口只解码一次，全屏和窗口化共用；比屏幕大的只解到盖满屏幕。</summary>
internal sealed class Backdrop
{
    private string? _path;
    private SoftwareBitmapSource _picture = null!;

    /// <summary>马上给出，解码好了自己显示出来。</summary>
    public ImageSource Show(string path)
    {
        if (_path != path)
        {
            (_path, _picture) = (path, new());
            Load(path, _picture);
        }
        return _picture;
    }

    private static async void Load(string path, SoftwareBitmapSource picture)
    {
        try
        {
            var (width, height) = ImageFile.LargestScreen;
            using var bitmap = await Task.Run(async () => await Picture.DecodeToCover(await File.ReadAllBytesAsync(path), width, height));
            await picture.SetBitmapAsync(bitmap);
        }
        catch (Exception e) when (e is PictureException or IOException or UnauthorizedAccessException) { Log.Warn($"背景图片显示不了：{path}", e); }
    }
}
