using DJCat.Core.Markdown;
using Windows.Win32;
using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.Dxgi.Common;
using Windows.Win32.Graphics.Imaging;
using Windows.Win32.System.Com;

namespace DJCat.Platform;

/// <summary>把矢量图画成位图：Windows 的图标只收位图。</summary>
internal static class SvgPicture
{
    /// <exception cref="ArgumentException">不是 SVG。</exception>
    public static unsafe IconImage Draw(byte[] data, int side)
    {
        var svg = SvgSize.Fit(data, side) ?? throw new ArgumentException("不是 SVG 图片");
        PInvoke.CoCreateInstance(PInvoke.CLSID_WICImagingFactory, null, CLSCTX.CLSCTX_INPROC_SERVER, out IWICImagingFactory pictures).ThrowOnFailure();
        PInvoke.D2D1CreateFactory(D2D1_FACTORY_TYPE.D2D1_FACTORY_TYPE_SINGLE_THREADED, typeof(ID2D1Factory).GUID, null, out var factory).ThrowOnFailure();
        var format = PInvoke.GUID_WICPixelFormat32bppPBGRA;
        pictures.CreateBitmap((uint)side, (uint)side, &format, WICBitmapCreateCacheOption.WICBitmapCacheOnLoad, out var bitmap);
        ((ID2D1Factory)factory).CreateWicBitmapRenderTarget(bitmap, new D2D1_RENDER_TARGET_PROPERTIES
        {
            pixelFormat = new() { format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, alphaMode = D2D1_ALPHA_MODE.D2D1_ALPHA_MODE_PREMULTIPLIED }, dpiX = 96, dpiY = 96,
        }, out var target);
        var canvas = (ID2D1DeviceContext5)target;
        canvas.CreateSvgDocument(PInvoke.SHCreateMemStream(svg), new D2D_SIZE_F { width = side, height = side }, out var document);
        canvas.BeginDraw();
        canvas.Clear(null);
        canvas.DrawSvgDocument(document);
        canvas.EndDraw(null, null);
        var pixels = new byte[side * side * 4];
        bitmap.CopyPixels(null, (uint)side * 4, pixels);
        return new(side, side, pixels);
    }
}
