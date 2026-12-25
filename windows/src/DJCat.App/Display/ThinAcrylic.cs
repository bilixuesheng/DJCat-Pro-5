using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace DJCat.App.Display;

/// <summary>Pro 5 那种很透的亚克力：后面的画面模糊了，只蒙一层淡淡的白，深色时是黑。WinUI 自带的亚克力几乎不透明。</summary>
/// <param name="tint">蒙的那一层有多浓；Pro 5 是 0x30。</param>
internal sealed partial class ThinAcrylic(double tint = 0x30 / 255.0) : SystemBackdrop
{
    private readonly Dictionary<ICompositionSupportsSystemBackdrop, DesktopAcrylicController> _controllers = [];

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        base.OnTargetConnected(target, root);
        Platform.SystemDispatcherQueue.Ensure(); // 材质由系统的合成器画，它要求线程上有系统自己的 DispatcherQueue
        var controller = _controllers[target] = new();
        Dress(controller, root);
        controller.AddSystemBackdropTarget(target);
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        base.OnTargetDisconnected(target);
        if (!_controllers.Remove(target, out var controller)) return;
        controller.RemoveSystemBackdropTarget(target);
        controller.Dispose();
    }

    /// <summary>换了深浅主题。</summary>
    protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        if (_controllers.TryGetValue(target, out var controller)) Dress(controller, root);
    }

    private void Dress(DesktopAcrylicController controller, XamlRoot root)
    {
        var isDark = root.Content is FrameworkElement { ActualTheme: ElementTheme.Dark };
        controller.TintColor = isDark ? Microsoft.UI.Colors.Black : Microsoft.UI.Colors.White;
        controller.TintOpacity = (float)tint;
        controller.LuminosityOpacity = 0;
        // 系统关了透明效果，或者为了省电不画模糊时用的颜色。
        controller.FallbackColor = isDark ? Windows.UI.Color.FromArgb(255, 0x2C, 0x2C, 0x2C) : Windows.UI.Color.FromArgb(255, 0xF9, 0xF9, 0xF9);
        // 和 Pro 5 一样，点到别的窗口去也还是透的。
        controller.SetSystemBackdropConfiguration(new() { IsInputActive = true, Theme = isDark ? SystemBackdropTheme.Dark : SystemBackdropTheme.Light });
    }
}
