using System.Runtime.InteropServices;
using System.Xml;
using DJCat.Core.AppStore;
using Windows.Graphics.Imaging;

namespace DJCat.Platform;

/// <summary>核对应用市场下回来的图片能不能显示。</summary>
public static class StoreImage
{
    /// <param name="isIcon">是 ICO：取最大的一张，原地换成 PNG。</param>
    public static async Task<bool> Check(string path, bool isIcon)
    {
        try
        {
            var data = await File.ReadAllBytesAsync(path).ConfigureAwait(false);
            // 显示时按扩展名分矢量图和位图，这里也一样；下载到一半的文件名是“名字.svg.….part”。
            if (Path.GetFileName(path).Contains(".svg", StringComparison.OrdinalIgnoreCase)) return IsSvg(data);
            using var stream = new MemoryStream(data, writable: false).AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(stream);
            if (!isIcon) return await Decodes(decoder, decoder.PixelWidth, decoder.PixelHeight).ConfigureAwait(false);
            BitmapFrame largest = await decoder.GetFrameAsync(0);
            for (var i = 1u; i < decoder.FrameCount; i++)
                if (await decoder.GetFrameAsync(i) is var frame && frame.PixelWidth > largest.PixelWidth) largest = frame;
            var pixels = await largest.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, new BitmapTransform(), ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
            await new IconImage((int)largest.PixelWidth, (int)largest.PixelHeight, pixels.DetachPixelData()).SavePng(path).ConfigureAwait(false);
            return true;
        }
        catch (Exception e) when (e is COMException or ArgumentException or IOException or UnauthorizedAccessException or XmlException) { return false; } // WIC 认不出的内容按坏法不同抛这几种
    }

    /// <summary>真的解一遍，缩得很小：坏在一半的图到这里才看得出来。</summary>
    private static async Task<bool> Decodes(BitmapDecoder decoder, uint width, uint height)
    {
        if (width == 0 || height == 0 || Math.Max(width, height) > ImageCache.LongestSide || (long)width * height > ImageCache.MostPixels) return false;
        var scale = Math.Min(1, 64.0 / Math.Max(width, height));
        var small = new BitmapTransform { ScaledWidth = Math.Max(1, (uint)(width * scale)), ScaledHeight = Math.Max(1, (uint)(height * scale)) };
        await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, small, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        return true;
    }

    private static bool IsSvg(byte[] data)
    {
        using var reader = XmlReader.Create(new MemoryStream(data), new() { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
        reader.MoveToContent();
        if (reader.LocalName != "svg") return false;
        while (reader.Read()) { }
        return true;
    }
}
