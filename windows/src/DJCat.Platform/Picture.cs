using System.Runtime.InteropServices.WindowsRuntime;
using DJCat.Core.Diagnostics;
using DJCat.Core.Markdown;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace DJCat.Platform;

/// <summary>读不出来的原因可以直接给人看。</summary>
public sealed class PictureException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>正文里的一张图片：按地址找到、下载、解码，缩到显示用得上的大小。</summary>
public static class Picture
{
    // 4K 全屏也够清楚；一篇最多 8 张，合计不过 128 MB。
    private const double MaxWidth = 3840, MaxHeight = 4096, MaxPixels = 4_000_000;

    private const long MaxFileBytes = 100 * 1024 * 1024;

    /// <summary>取回图片文件的内容。</summary>
    /// <exception cref="PictureException">找不到、下载失败或地址不支持。</exception>
    public static async Task<byte[]> Read(ImageAddress address, CancellationToken cancel)
    {
        switch (address.Place)
        {
            case ImagePlace.Remote:
                try { return await ImageDownload.Fetch(address.Value, cancel).ConfigureAwait(false); }
                catch (Exception e) when (e is not OperationCanceledException || !cancel.IsCancellationRequested) { throw new PictureException("图片下载失败", e); }
            case ImagePlace.Local:
                await WaitWhileWritten(address.Value, cancel).ConfigureAwait(false);
                try
                {
                    var file = new FileInfo(address.Value);
                    if (!file.Exists) throw new PictureException("找不到图片");
                    if (file.Length > MaxFileBytes) throw new PictureException("无法读取图片");
                    return await File.ReadAllBytesAsync(address.Value, cancel).ConfigureAwait(false);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { throw new PictureException("无法读取图片", e); }
            default:
                throw new PictureException("不支持的图片地址");
        }
    }

    /// <summary>解码成能直接显示的位图，动图取第一帧，照片按拍摄方向摆正。</summary>
    /// <exception cref="PictureException">不是图片，或者大得离谱。</exception>
    /// <param name="remote">网上来的图卡得更紧。</param>
    public static Task<SoftwareBitmap> Decode(byte[] data, bool remote) =>
        Decode(data, remote ? 8192u : 30_000u, remote ? 20_000_000L : 100_000_000L, (width, height) => Math.Min(Math.Sqrt(MaxPixels / (width * height)), Math.Min(MaxWidth / width, MaxHeight / height)));

    /// <summary>铺满一块区域的背景图：比它大的缩到刚好盖满。手机照片原样解开要占上百 MB。</summary>
    /// <exception cref="PictureException">不是图片。</exception>
    public static Task<SoftwareBitmap> DecodeToCover(byte[] data, int width, int height) => Decode(data, uint.MaxValue, long.MaxValue, (w, h) => Math.Max(width / w, height / h));

    /// <summary>同上，摆正、缩好以后仍是一个图片文件（不压缩的 TIFF），给只收文件的合成器。</summary>
    /// <exception cref="PictureException">不是图片。</exception>
    public static async Task<IRandomAccessStream> Unpack(byte[] data, int width, int height)
    {
        using var bitmap = await DecodeToCover(data, width, height);
        var file = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.TiffEncoderId, file, [new("TiffCompressionMethod", new((byte)1, PropertyType.UInt8))]);
        encoder.SetSoftwareBitmap(bitmap);
        await encoder.FlushAsync();
        file.Seek(0);
        return file;
    }

    /// <param name="scaleFor">摆正以后的宽和高要缩到几倍；大于 1 的不放大。</param>
    private static async Task<SoftwareBitmap> Decode(byte[] data, uint longest, long pixels, Func<double, double, double> scaleFor)
    {
        try
        {
            using var stream = new MemoryStream(data, writable: false).AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(stream);
            uint width = decoder.PixelWidth, height = decoder.PixelHeight;
            if (width == 0 || height == 0 || width > longest || height > longest || (long)width * height > pixels) throw new PictureException("无法读取图片");
            var scale = Math.Min(1, scaleFor(decoder.OrientedPixelWidth, decoder.OrientedPixelHeight));
            var transform = new BitmapTransform { InterpolationMode = BitmapInterpolationMode.Fant, ScaledWidth = Scaled(width), ScaledHeight = Scaled(height) };
            return await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);

            uint Scaled(uint length) => Math.Max(1, (uint)(length * scale));
        }
        catch (Exception e) when (e is not (PictureException or OutOfMemoryException)) { throw new PictureException("无法读取图片", e); } // WIC 按坏法不同抛各种异常
    }

    /// <summary>这是哪种图片（扩展名，带点）；不是图片、显示不了，或者不是投送认得的格式时是 null。</summary>
    public static async Task<string?> Format(byte[] data)
    {
        if (SvgSize.Read(data) is not null) return ".svg";
        try
        {
            using var _ = await Decode(data, remote: true);
            using var stream = new MemoryStream(data, writable: false).AsRandomAccessStream();
            return (await BitmapDecoder.CreateAsync(stream)).DecoderInformation.FileExtensions.Select(e => e.ToLowerInvariant()).FirstOrDefault(ImageAddress.Extensions.Contains);
        }
        catch (PictureException) { return null; }
    }

    // 给 AI 看的图：长边再长也看不出更多，服务端一张最多收 1.5 MB。
    private const double LongestForAI = 2400;
    private const int LargestForAI = 1_500_000;

    /// <summary>读一张图，压成能发给 AI 的 JPEG；读不出来、怎么压都太大的是 null。</summary>
    public static async Task<byte[]?> ForAI(ImageAddress address, CancellationToken cancel)
    {
        try
        {
            var data = await Read(address, cancel).ConfigureAwait(false);
            var remote = address.Place == ImagePlace.Remote;
            using var bitmap = await Decode(data, remote ? 8192u : 30_000u, remote ? 20_000_000L : 100_000_000L, (width, height) => LongestForAI / Math.Max(width, height)).ConfigureAwait(false);
            var pixels = new byte[4 * bitmap.PixelWidth * bitmap.PixelHeight];
            bitmap.CopyToBuffer(pixels.AsBuffer());
            for (var i = 0; i < pixels.Length; i += 4) // 透明处垫白；颜色已经乘过透明度，加上缺的那一份就是
            {
                var white = (byte)(255 - pixels[i + 3]);
                (pixels[i], pixels[i + 1], pixels[i + 2]) = ((byte)(pixels[i] + white), (byte)(pixels[i + 1] + white), (byte)(pixels[i + 2] + white));
            }
            foreach (var quality in (float[])[0.85f, 0.75f, 0.65f, 0.55f, 0.45f])
            {
                cancel.ThrowIfCancellationRequested();
                using var stream = new InMemoryRandomAccessStream();
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, stream, [new("ImageQuality", new(quality, PropertyType.Single))]);
                encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, pixels);
                await encoder.FlushAsync();
                if (stream.Size > LargestForAI) continue;
                var file = new MemoryStream((int)stream.Size);
                await stream.AsStreamForRead().CopyToAsync(file, cancel).ConfigureAwait(false);
                return file.ToArray();
            }
            return null;
        }
        catch (PictureException e)
        {
            Log.Warn($"这张图 AI 看不到：{address.Name}，{e.Message}", e.InnerException);
            return null;
        }
    }

    /// <summary>把剪贴板里的截图存成 PNG。有的程序给的透明度全是 0，那不是真的看不见，按不透明存。</summary>
    public static async Task SavePng(IRandomAccessStream picture, string path)
    {
        using var _ = picture;
        var decoder = await BitmapDecoder.CreateAsync(picture);
        var pixels = (await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, new BitmapTransform(), ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage)).DetachPixelData();
        var isOpaque = true;
        for (var i = 3; i < pixels.Length && isOpaque; i += 4) isOpaque = pixels[i] == 0;
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, isOpaque ? BitmapAlphaMode.Ignore : BitmapAlphaMode.Straight, decoder.OrientedPixelWidth, decoder.OrientedPixelHeight, 96, 96, pixels);
        await encoder.FlushAsync();
        await using var file = File.Create(path);
        await stream.AsStreamForRead().CopyToAsync(file).ConfigureAwait(false);
    }

    /// <summary>刚粘贴的图先写成同一文件夹里的 <c>.名字.tmp</c> 再改名；紧接着就投送时等它写完，不当成找不到。</summary>
    private static async Task WaitWhileWritten(string path, CancellationToken cancel)
    {
        var writing = Path.Join(Path.GetDirectoryName(path), $".{Path.GetFileName(path)}.tmp");
        for (var i = 0; i < 600 && !File.Exists(path) && File.Exists(writing); i++) await Task.Delay(50, cancel).ConfigureAwait(false);
    }
}
