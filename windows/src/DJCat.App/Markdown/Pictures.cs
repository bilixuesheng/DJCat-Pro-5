using DJCat.Core.Diagnostics;
using DJCat.Core.Markdown;
using DJCat.Platform;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace DJCat.App.Markdown;

/// <summary>可以显示的图片和它的原大。</summary>
internal sealed record LoadedPicture(ImageSource Source, double Width, double Height);

/// <summary>一篇正文里的图片：同一个地址只读一次，投送切换全屏和窗口化时接着用；丢掉它就停下还没读完的。</summary>
/// <param name="root">短名字（<c>粘贴图片/…</c>）相对的文件夹。</param>
internal sealed partial class Pictures(string root) : IDisposable
{
    private readonly Dictionary<string, Task<LoadedPicture>> _loads = [];
    private readonly CancellationTokenSource _cancel = new();

    /// <summary>失败时抛 <see cref="PictureException"/>，它的话可以直接给人看。只在界面线程上用。</summary>
    public Task<LoadedPicture> Load(string source)
    {
        if (!_loads.TryGetValue(source, out var load)) _loads[source] = load = LoadNow(ImageAddress.Parse(source, root), _cancel.Token);
        return load;
    }

    private static async Task<LoadedPicture> LoadNow(ImageAddress address, CancellationToken cancel)
    {
        try
        {
            var data = await Task.Run(() => Picture.Read(address, cancel), cancel);
            if (SvgSize.Read(data) is { } size)
            {
                var svg = new SvgImageSource();
                using var stream = new MemoryStream(data).AsRandomAccessStream();
                return await svg.SetSourceAsync(stream) == SvgImageSourceLoadStatus.Success ? new(svg, size.Width, size.Height) : throw new PictureException("无法读取图片");
            }
            using var bitmap = await Task.Run(() => Picture.Decode(data, address.Place == ImagePlace.Remote), cancel);
            cancel.ThrowIfCancellationRequested();
            var source = new SoftwareBitmapSource();
            await source.SetBitmapAsync(bitmap);
            return new(source, bitmap.PixelWidth, bitmap.PixelHeight);
        }
        catch (PictureException e)
        {
            Log.Warn($"{e.Message}：{address.Name}", e.InnerException);
            throw;
        }
    }

    public void Dispose() => _cancel.Cancel();
}
