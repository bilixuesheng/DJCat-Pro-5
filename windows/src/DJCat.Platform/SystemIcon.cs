using System.ComponentModel;
using DJCat.Core.Diagnostics;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace DJCat.Platform;

/// <summary>一张图片做成的 Windows 图标：小的用在托盘和标题栏，大的用在任务栏和 Alt+Tab。</summary>
public sealed class SystemIcon : IDisposable
{
    private SystemIcon(string file, Func<int, HICON> load) => (File, Small, Big) = (file, load(PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXSMICON)), load(PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXICON)));

    /// <summary>它是用哪个文件做的。</summary>
    public string File { get; }
    internal HICON Small { get; }
    internal HICON Big { get; }

    // 从 .ico 文件里挑大小最合适的。
    private static unsafe SystemIcon FromIco(string file) => new(file, size =>
    {
        fixed (char* name = file)
        {
            var icon = PInvoke.LoadImage(HINSTANCE.Null, name, GDI_IMAGE_TYPE.IMAGE_ICON, size, size, IMAGE_FLAGS.LR_LOADFROMFILE);
            return icon.IsNull ? throw new Win32Exception() : new HICON(icon.Value);
        }
    });

    /// <summary>任意图片文件；读不了的用 <paramref name="fallback"/>（.ico）。</summary>
    public static async Task<SystemIcon> Load(string file, string fallback)
    {
        try
        {
            if (Path.GetExtension(file).Equals(".ico", StringComparison.OrdinalIgnoreCase)) return FromIco(file);
            var png = await Task.Run(async () => await (await IconImage.Read(file).ConfigureAwait(false))[0].Square().ToPng().ConfigureAwait(false));
            return new(file, size => FromPng(png, size));
        }
        catch (Exception e) when (e is IOException or Win32Exception)
        {
            Log.Warn($"图标用不了，换回默认的：{file}", e);
            return FromIco(fallback);
        }
    }

    // 图标资源里可以直接放 PNG，缩放和透明度都由 Windows 处理。
    private static unsafe HICON FromPng(byte[] png, int size)
    {
        fixed (byte* data = png)
        {
            var icon = PInvoke.CreateIconFromResourceEx(data, (uint)png.Length, true, 0x00030000, size, size, 0);
            return icon.IsNull ? throw new Win32Exception() : icon;
        }
    }

    /// <summary>给窗口换上。窗口还开着时不能放掉它。</summary>
    public void PutOn(nint window)
    {
        PInvoke.SendMessage(new HWND(window), PInvoke.WM_SETICON, new WPARAM(PInvoke.ICON_SMALL), Handle(Small));
        PInvoke.SendMessage(new HWND(window), PInvoke.WM_SETICON, new WPARAM(PInvoke.ICON_BIG), Handle(Big));

        static unsafe LPARAM Handle(HICON icon) => new((nint)icon.Value);
    }

    public void Dispose()
    {
        PInvoke.DestroyIcon(Small);
        PInvoke.DestroyIcon(Big);
    }
}
