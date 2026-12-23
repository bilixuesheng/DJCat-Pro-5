using System.Numerics;
using DJCat.App.Shell;
using DJCat.Core.Diagnostics;
using DJCat.Core.Settings;
using DJCat.Platform;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace DJCat.App.Home;

/// <summary>主页横幅的图：按设置的来源、缩放和亮度铺满，下面四成渐渐消失。</summary>
public sealed partial class Banner : Grid
{
    private const float Radius = 10;
    private readonly BannerSettings _settings;
    private readonly CompositionSurfaceBrush _picture;
    private readonly SpriteVisual _dim;
    private int _load; // 连着换图时只要最后一张

    internal Banner(BannerSettings settings, Bindings bindings)
    {
        _settings = settings;
        var compositor = CompositionTarget.GetCompositorForCurrentThread();
        var fade = compositor.CreateLinearGradientBrush();
        (fade.StartPoint, fade.EndPoint) = (Vector2.Zero, Vector2.UnitY);
        fade.ColorStops.Add(compositor.CreateColorGradientStop(0.6f, Microsoft.UI.Colors.White));
        fade.ColorStops.Add(compositor.CreateColorGradientStop(1, Microsoft.UI.Colors.Transparent));

        _picture = compositor.CreateSurfaceBrush();
        _picture.BitmapInterpolationMode = CompositionBitmapInterpolationMode.MagLinearMinLinearMipLinear;
        var stack = compositor.CreateContainerVisual();
        stack.RelativeSizeAdjustment = Vector2.One;
        stack.Children.InsertAtTop(Layer(_picture));
        stack.Children.InsertAtTop(_dim = Layer(compositor.CreateColorBrush(Microsoft.UI.Colors.Black)));
        var clip = compositor.CreateRectangleClip(0, 0, 0, 0, new(Radius), new(Radius), new(Radius), new(Radius));
        stack.Clip = clip;
        SizeChanged += (_, e) => (clip.Right, clip.Bottom) = ((float)e.NewSize.Width, (float)e.NewSize.Height);
        ElementCompositionPreview.SetElementChildVisual(this, stack);

        bindings.Follow(settings.Brightness, percent => _dim.Opacity = 1 - percent / 100f);
        bindings.Follow(settings.Scale, scale => (_picture.Stretch, _picture.VerticalAlignmentRatio) = scale switch
        {
            ImageScale.Stretch => (CompositionStretch.Fill, 0.5f),
            ImageScale.CoverTop => (CompositionStretch.UniformToFill, 0),
            ImageScale.CoverBottom => (CompositionStretch.UniformToFill, 1),
            _ => (CompositionStretch.UniformToFill, 0.5f),
        });
        bindings.Follow(settings.Image, _ => Load());
        bindings.Watch(settings.ImagePath, _ => Load());
        bindings.OnDispose(() =>
        {
            _load++; // 还在解码的也不要了
            (_picture.Surface as LoadedImageSurface)?.Dispose();
        });

        SpriteVisual Layer(CompositionBrush brush)
        {
            var masked = compositor.CreateMaskBrush();
            (masked.Source, masked.Mask) = (brush, fade);
            var layer = compositor.CreateSpriteVisual();
            (layer.RelativeSizeAdjustment, layer.Brush) = (Vector2.One, masked);
            return layer;
        }
    }

    private static string Preset(BannerImage image) => Path.Combine(AppContext.BaseDirectory, "Assets", "Banner", image switch
    {
        BannerImage.School => "home.png",
        BannerImage.LuoXiaohei2 => "luoxiaoheimiao2.jpg",
        BannerImage.LuoXiaohei3 => "luoxiaoheimiao3.jpg",
        _ => "luoxiaoheimiao.jpg",
    });

    private async void Load()
    {
        var turn = ++_load;
        var custom = _settings.Image.Value == BannerImage.Custom ? _settings.ImagePath.Value : "";
        // 自定义的图不在了或者读不出来，就用默认的预设。
        foreach (var path in (string[])(custom.Length > 0 ? [custom, Preset(BannerImage.LuoXiaohei)] : [Preset(_settings.Image.Value)]))
        {
            if (await Decode(path) is not { } surface) continue;
            if (turn != _load)
            {
                surface.Dispose();
                return;
            }
            var old = _picture.Surface as LoadedImageSurface;
            _picture.Surface = surface;
            old?.Dispose();
            return;
        }
    }

    private static async Task<LoadedImageSurface?> Decode(string path)
    {
        try
        {
            // 从内存里解码，不占着用户的文件；几千万像素的照片只解到盖满屏幕。
            var data = await File.ReadAllBytesAsync(path);
            var (width, height) = ImageFile.LargestScreen;
            var longest = await Picture.LongestToCover(data, width, height);
            var surface = LoadedImageSurface.StartLoadFromStream(new MemoryStream(data).AsRandomAccessStream(), new Size(longest, longest));
            var loaded = new TaskCompletionSource<LoadedImageSourceLoadStatus>();
            surface.LoadCompleted += (_, e) => loaded.TrySetResult(e.Status);
            if (await loaded.Task == LoadedImageSourceLoadStatus.Success) return surface;
            surface.Dispose();
            Log.Warn($"横幅图片解码失败：{path}");
        }
        catch (Exception e) // 坏图按坏法不同抛各种异常
        {
            Log.Warn($"读不了横幅图片 {path}", e);
        }
        return null;
    }
}
