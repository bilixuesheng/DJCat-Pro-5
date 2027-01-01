using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace DJCat.Probe;

/// <summary>屏幕上某一刻的像素，BGRA，从上到下。</summary>
internal sealed record Shot(int Width, int Height, byte[] Pixels)
{
    public (byte R, byte G, byte B) this[int x, int y]
    {
        get
        {
            var i = (y * Width + x) * 4;
            return (Pixels[i + 2], Pixels[i + 1], Pixels[i]);
        }
    }

    /// <summary>只留这一块。</summary>
    public Shot Crop(int left, int top, int right, int bottom)
    {
        (left, top, right, bottom) = (Math.Max(left, 0), Math.Max(top, 0), Math.Min(right, Width), Math.Min(bottom, Height));
        var pixels = new byte[(right - left) * (bottom - top) * 4];
        for (var y = top; y < bottom; y++) Pixels.AsSpan((y * Width + left) * 4, (right - left) * 4).CopyTo(pixels.AsSpan((y - top) * (right - left) * 4));
        return new(right - left, bottom - top, pixels);
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Bgr32, null, Pixels, Width * 4)) } };
        using var file = File.Create(path);
        encoder.Save(file);
    }
}

internal static unsafe class Screen
{
    public static int Width => PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXSCREEN);
    public static int Height => PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CYSCREEN);

    /// <summary>换分辨率；这台机器不支持就算了。</summary>
    public static void TryResize(int width, int height)
    {
        var mode = new DEVMODEW { dmSize = (ushort)sizeof(DEVMODEW), dmPelsWidth = (uint)width, dmPelsHeight = (uint)height, dmFields = DEVMODE_FIELD_FLAGS.DM_PELSWIDTH | DEVMODE_FIELD_FLAGS.DM_PELSHEIGHT };
        Console.WriteLine($"换成 {width} × {height}：{PInvoke.ChangeDisplaySettings(&mode, 0)}");
        Thread.Sleep(1500);
    }

    public static (byte R, byte G, byte B) Pixel(int x, int y)
    {
        var screen = PInvoke.GetDC(HWND.Null);
        var color = PInvoke.GetPixel(screen, x, y).Value;
        _ = PInvoke.ReleaseDC(HWND.Null, screen);
        return ((byte)color, (byte)(color >> 8), (byte)(color >> 16));
    }

    public static Shot Capture() => Capture(0, 0, Width, Height);

    /// <summary>只截这一块，比截整屏快得多。</summary>
    public static Shot Capture(int left, int top, int w, int h)
    {
        var screen = PInvoke.GetDC(HWND.Null);
        var memory = PInvoke.CreateCompatibleDC(screen);
        var info = new BITMAPINFO { bmiHeader = new() { biSize = (uint)sizeof(BITMAPINFOHEADER), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 } };
        void* bits;
        var bitmap = PInvoke.CreateDIBSection(screen, &info, DIB_USAGE.DIB_RGB_COLORS, &bits, HANDLE.Null, 0);
        var old = PInvoke.SelectObject(memory, bitmap);
        PInvoke.BitBlt(memory, 0, 0, w, h, screen, left, top, ROP_CODE.SRCCOPY | ROP_CODE.CAPTUREBLT);
        var pixels = new Span<byte>(bits, w * h * 4).ToArray();
        PInvoke.SelectObject(memory, old);
        PInvoke.DeleteObject(bitmap);
        PInvoke.DeleteDC(memory);
        _ = PInvoke.ReleaseDC(HWND.Null, screen);
        return new(w, h, pixels);
    }
}
