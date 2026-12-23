using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;

namespace DJCat.App.Shell;

/// <summary>
/// 换页都用 <see cref="Frame"/>，动画是 WinUI 自带的。它每次都要一张新的 Page，而我们的页面建好后一直留着（滚动位置、填到一半的内容都在里面），
/// 所以给它的是这张空页，真正的页面作为参数放进来。
/// </summary>
public sealed partial class HostPage : Page
{
    public HostPage() => InitializeComponent();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        var page = (FrameworkElement)e.Parameter;
        if ((page.Parent ?? VisualTreeHelper.GetParent(page)) is HostPage last) last.Content = null; // 上次放它的那张
        Content = page;
    }
}

internal static class Navigation
{
    /// <param name="transition">没有就直接换上。</param>
    public static void Show(this Frame frame, FrameworkElement page, NavigationTransitionInfo? transition = null) =>
        frame.Navigate(typeof(HostPage), page, transition ?? new SuppressNavigationTransitionInfo());

    /// <summary>同级之间、上下级之间的推移：往后走新的从右边来，往回走从左边来。</summary>
    public static NavigationTransitionInfo Slide(bool isForward) =>
        new SlideNavigationTransitionInfo { Effect = isForward ? SlideNavigationTransitionEffect.FromRight : SlideNavigationTransitionEffect.FromLeft };
}
