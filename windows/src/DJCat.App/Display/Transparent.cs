using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace DJCat.App.Display;

/// <summary>没有底的窗口：没画东西的地方透出后面的桌面。窗口本身的透明由 <see cref="Platform.StageWindow"/> 负责。</summary>
internal sealed partial class Transparent : SystemBackdrop
{
    private Windows.UI.Composition.Compositor? _compositor;

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        base.OnTargetConnected(target, root);
        // 系统的合成器要求线程上有系统自己的 DispatcherQueue。
        Platform.SystemDispatcherQueue.Ensure();
        _compositor ??= new();
        target.SystemBackdrop = _compositor.CreateColorBrush(Microsoft.UI.Colors.Transparent);
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        base.OnTargetDisconnected(target);
        target.SystemBackdrop = null;
    }

    // 跟着深浅主题和是否激活换样子是系统材质的事，透明的不用。
    protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot root) { }
}
