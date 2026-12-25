using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace DJCat.App.Tray;

/// <summary>WinUI 自带的薄亚克力，比菜单默认的那种透。现成的 <see cref="DesktopAcrylicBackdrop"/> 选不了是哪一种，所以自己接上控制器，颜色和浓淡都是系统给的，只换透不了时的底色。</summary>
internal sealed partial class ThinAcrylic : SystemBackdrop
{
    private readonly Dictionary<ICompositionSupportsSystemBackdrop, DesktopAcrylicController> _controllers = []; // 二级菜单和一级的各接一个

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        base.OnTargetConnected(target, root);
        Platform.SystemDispatcherQueue.Ensure(); // 材质由系统的合成器画，它要求线程上有系统自己的 DispatcherQueue
        var controller = _controllers[target] = new() { Kind = DesktopAcrylicKind.Thin };
        var configuration = GetDefaultSystemBackdropConfiguration(target, root);
        controller.SetSystemBackdropConfiguration(configuration);
        controller.AddSystemBackdropTarget(target);
        // 透不了的时候（系统关了透明效果、没有显卡），薄亚克力自己的底色是一块灰，换成 WinUI 菜单平时的底色。放在最后：改过以后它就不再按深浅给别的颜色了。
        controller.FallbackColor = configuration.Theme == SystemBackdropTheme.Dark ? Color.FromArgb(255, 0x2C, 0x2C, 0x2C) : Color.FromArgb(255, 0xF9, 0xF9, 0xF9);
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        base.OnTargetDisconnected(target);
        if (!_controllers.Remove(target, out var controller)) return;
        controller.RemoveSystemBackdropTarget(target);
        controller.Dispose();
    }
}
