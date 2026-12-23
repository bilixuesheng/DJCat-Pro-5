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

    public static Shot Capture()
    {
        int w = Width, h = Height;
        var screen = PInvoke.GetDC(HWND.Null);
        var memory = PInvoke.CreateCompatibleDC(screen);
        var info = new BITMAPINFO { bmiHeader = new() { biSize = (uint)sizeof(BITMAPINFOHEADER), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 } };
        void* bits;
        var bitmap = PInvoke.CreateDIBSection(screen, &info, DIB_USAGE.DIB_RGB_COLORS, &bits, HANDLE.Null, 0);
        var old = PInvoke.SelectObject(memory, bitmap);
        PInvoke.BitBlt(memory, 0, 0, w, h, screen, 0, 0, ROP_CODE.SRCCOPY | ROP_CODE.CAPTUREBLT);
        var pixels = new Span<byte>(bits, w * h * 4).ToArray();
        PInvoke.SelectObject(memory, old);
        PInvoke.DeleteObject(bitmap);
        PInvoke.DeleteDC(memory);
        _ = PInvoke.ReleaseDC(HWND.Null, screen);
        return new(w, h, pixels);
    }
}
