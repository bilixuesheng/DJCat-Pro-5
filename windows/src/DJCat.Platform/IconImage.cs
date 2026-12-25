using System.Runtime.InteropServices;
using DJCat.Core.Diagnostics;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.Win32;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace DJCat.Platform;

/// <summary>一张图标，BGRA 预乘像素。</summary>
public sealed record IconImage(int Width, int Height, byte[] Pixels)
{
    private const int IconSize = 64, IconsAtOnce = 100, LongestSide = 256;

    /// <summary>图片文件是它自己；ICO、EXE 和 DLL 是里面的全部图标。</summary>
    /// <exception cref="IOException">文件不在、读不懂或者里面没有图标，说明可以直接给人看。</exception>
    public static async Task<IReadOnlyList<IconImage>> Read(string path)
    {
        if (!File.Exists(path)) throw new IOException("图标文件不存在");
        List<IconImage> images;
        try
        {
            images = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".ico" or ".exe" or ".dll" => ReadIcons(path),
                ".svg" => [SvgPicture.Draw(await File.ReadAllBytesAsync(path).ConfigureAwait(false), LongestSide)],
                _ => [await ReadPicture(path).ConfigureAwait(false)],
            };
        }
        catch (Exception e) when (e is COMException or ArgumentException or UnauthorizedAccessException)
        {
            throw new IOException($"无法读取图标文件: {e.Reason()}", e);
        }
        return images.Count > 0 ? images : throw new IOException("文件中没有可用图标");
    }

    public async Task SavePng(string path)
    {
        var png = await ToPng().ConfigureAwait(false);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, png).ConfigureAwait(false);
    }

    public async Task<byte[]> ToPng()
    {
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)Width, (uint)Height, 96, 96, Pixels);
        await encoder.FlushAsync();
        var png = new MemoryStream((int)stream.Size);
        await stream.AsStreamForRead().CopyToAsync(png).ConfigureAwait(false);
        return png.ToArray();
    }

    /// <summary>四周补上透明的，变成正方形，图在正中。</summary>
    public IconImage Square()
    {
        if (Width == Height) return this;
        var side = Math.Max(Width, Height);
        var (pixels, left, top) = (new byte[side * side * 4], (side - Width) / 2, (side - Height) / 2);
        for (var y = 0; y < Height; y++) Pixels.AsSpan(y * Width * 4, Width * 4).CopyTo(pixels.AsSpan(((top + y) * side + left) * 4));
        return new(side, side, pixels);
    }

    private static async Task<IconImage> ReadPicture(string path)
    {
        using var file = File.OpenRead(path);
        var decoder = await BitmapDecoder.CreateAsync(file.AsRandomAccessStream());
        // 图标最大也就显示几十像素，几千万像素的照片没必要原样存。
        var scale = Math.Min(1, (double)LongestSide / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
        uint width = Math.Max(1, (uint)(decoder.PixelWidth * scale)), height = Math.Max(1, (uint)(decoder.PixelHeight * scale));
        var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            new BitmapTransform { ScaledWidth = width, ScaledHeight = height, InterpolationMode = BitmapInterpolationMode.Fant }, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
        if (decoder.OrientedPixelWidth != decoder.PixelWidth) (width, height) = (height, width); // 横着存的竖拍照片，摆正以后宽高对调
        return new((int)width, (int)height, pixels.DetachPixelData());
    }

    private static unsafe List<IconImage> ReadIcons(string path)
    {
        // 每问一次系统都要重新打开文件，有的 DLL 里有几百个，一次拿一批；也不全拿：一个进程能有的图标有限。
        List<IconImage> images = [];
        var batch = stackalloc HICON[IconsAtOnce];
        fixed (char* file = path)
        for (int start = 0, count = (int)PInvoke.PrivateExtractIcons(file, 0, 0, 0, null, null, 0, 0); start < count; start += IconsAtOnce)
        {
            new Span<HICON>(batch, IconsAtOnce).Clear();
            PInvoke.PrivateExtractIcons(file, start, IconSize, IconSize, batch, null, (uint)Math.Min(IconsAtOnce, count - start), 0);
            for (var i = 0; i < IconsAtOnce; i++)
            {
                if (batch[i].IsNull) continue;
                if (FromIcon(batch[i]) is { } image) images.Add(image);
                PInvoke.DestroyIcon(batch[i]);
            }
        }
        return images;
    }

    private static unsafe IconImage? FromIcon(HICON icon)
    {
        ICONINFO info;
        if (!PInvoke.GetIconInfo(icon, &info)) return null;
        try
        {
            BITMAP bitmap;
            // 没有彩色位图的是上古的单色图标，不要。
            if (info.hbmColor.IsNull || PInvoke.GetObject((HGDIOBJ)info.hbmColor.Value, sizeof(BITMAP), &bitmap) == 0) return null;
            int width = bitmap.bmWidth, height = bitmap.bmHeight;
            byte[] color = Bits(info.hbmColor, width, height), mask = Bits(info.hbmMask, width, height);
            var hasAlpha = false;
            for (var i = 3; i < color.Length; i += 4) hasAlpha |= color[i] != 0;
            for (var i = 0; i < color.Length; i += 4)
            {
                // 老图标没有透明度，由另一张黑白图说哪里透明。
                var alpha = hasAlpha ? color[i + 3] : (byte)(mask[i] == 0 ? 255 : 0);
                for (var c = 0; c < 3; c++) color[i + c] = (byte)(color[i + c] * alpha / 255);
                color[i + 3] = alpha;
            }
            return new(width, height, color);
        }
        finally
        {
            PInvoke.DeleteObject((HGDIOBJ)info.hbmColor.Value);
            PInvoke.DeleteObject((HGDIOBJ)info.hbmMask.Value);
        }
    }

    /// <summary>位图的像素，从上到下，每个 4 字节。</summary>
    private static unsafe byte[] Bits(HBITMAP bitmap, int width, int height)
    {
        var pixels = new byte[width * height * 4];
        var info = new BITMAPINFO { bmiHeader = new() { biSize = (uint)sizeof(BITMAPINFOHEADER), biWidth = width, biHeight = -height, biPlanes = 1, biBitCount = 32 } };
        var screen = PInvoke.GetDC(default);
        fixed (byte* p = pixels) PInvoke.GetDIBits(screen, bitmap, 0, (uint)height, p, &info, DIB_USAGE.DIB_RGB_COLORS);
        PInvoke.ReleaseDC(default, screen);
        return pixels;
    }
}
