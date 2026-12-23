using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;

namespace DJCat.App.Shell;

/// <summary>
/// 换页都用 <see cref="Frame"/>，动画是 WinUI 自带的。要一直留着的页面各是一种 <see cref="Page"/>，写上 <c>NavigationCacheMode="Required"</c>，由 Frame 留着；
/// 内容每次新建的（设置的每一级、应用市场翻的每一页）放进这张空页。留着的内容不能换到另一张空页里去：它第二次露面时 WinUI 会崩溃。
/// </summary>
public sealed partial class HostPage : Page
{
    public HostPage() => InitializeComponent();

    protected override void OnNavigatedTo(NavigationEventArgs e) => Content = (UIElement)e.Parameter;
}

internal static class Navigation
{
    /// <summary>去这种页面，给出那一页：头一次去是新建的，以后看它自己留不留。</summary>
    /// <param name="transition">没有就直接换上。</param>
    public static T Show<T>(this Frame frame, NavigationTransitionInfo? transition = null) where T : Page
    {
        frame.Navigate(typeof(T), null, transition ?? new SuppressNavigationTransitionInfo());
        return (T)frame.Content;
    }

    /// <param name="content">刚建好的，没在别处显示过。</param>
    public static void Show(this Frame frame, UIElement content, NavigationTransitionInfo? transition = null) =>
        frame.Navigate(typeof(HostPage), content, transition ?? new SuppressNavigationTransitionInfo());

    /// <summary>同级之间、上下级之间的推移：往后走新的从右边来，往回走从左边来。</summary>
    public static NavigationTransitionInfo Slide(bool isForward) =>
        new SlideNavigationTransitionInfo { Effect = isForward ? SlideNavigationTransitionEffect.FromRight : SlideNavigationTransitionEffect.FromLeft };
}
