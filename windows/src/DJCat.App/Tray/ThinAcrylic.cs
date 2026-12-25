using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace DJCat.App.Tray;

/// <summary>WinUI 自带的薄亚克力，比菜单默认的那种透。现成的 <see cref="DesktopAcrylicBackdrop"/> 选不了是哪一种，所以自己接上控制器，颜色和浓淡都是系统给的。</summary>
internal sealed partial class ThinAcrylic : SystemBackdrop
{
    private readonly Dictionary<ICompositionSupportsSystemBackdrop, DesktopAcrylicController> _controllers = []; // 二级菜单和一级的各接一个

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        base.OnTargetConnected(target, root);
        Platform.SystemDispatcherQueue.Ensure(); // 材质由系统的合成器画，它要求线程上有系统自己的 DispatcherQueue
        var controller = _controllers[target] = new() { Kind = DesktopAcrylicKind.Thin };
        controller.SetSystemBackdropConfiguration(GetDefaultSystemBackdropConfiguration(target, root));
        controller.AddSystemBackdropTarget(target);
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        base.OnTargetDisconnected(target);
        if (!_controllers.Remove(target, out var controller)) return;
        controller.RemoveSystemBackdropTarget(target);
        controller.Dispose();
    }
}
