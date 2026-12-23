using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace DJCat.App.Shell;

/// <summary>一处地方换内容时的动画：旧的淡出，新的淡入，同时推移或缩放。全在合成器里走，界面线程忙也不掉帧。</summary>
internal static class Motion
{
    /// <summary>进入下一级和返回时推移的距离，与 Win11 设置相同。</summary>
    public const float Step = 150;

    /// <summary>推移：<paramref name="to"/> 从 <paramref name="travel"/> 那边滑进来，<paramref name="from"/> 同速滑到对面。</summary>
    public static void Slide(UIElement from, UIElement to, float travel) => Swap(from, to, (compositor, element, entering) =>
    {
        var ease = compositor.CreateCubicBezierEasingFunction(new(0, 0), new(0, 1));
        var time = TimeSpan.FromMilliseconds(300);
        element.StartAnimation(Vector(compositor, "Translation", entering ? new(travel, 0, 0) : default, entering ? default : new(-travel, 0, 0), ease, time));
        element.StartAnimation(Fade(compositor, entering, ease, time));
    });

    /// <summary>换一页：新的一页由小放大，曲线照 WinUI 的 DrillIn。</summary>
    public static void Drill(UIElement from, UIElement to) => Swap(from, to, (compositor, element, entering) =>
    {
        element.CenterPoint = new(element.ActualSize / 2, 0);
        var settle = compositor.CreateCubicBezierEasingFunction(new(0.1f, 0.9f), new(0.2f, 1));
        element.StartAnimation(Vector(compositor, "Scale", entering ? new(0.94f, 0.94f, 1) : Vector3.One, entering ? Vector3.One : new(1.04f, 1.04f, 1), settle, TimeSpan.FromMilliseconds(783)));
        element.StartAnimation(Fade(compositor, entering, compositor.CreateCubicBezierEasingFunction(new(0.17f, 0.17f), new(0, 1)), TimeSpan.FromMilliseconds(entering ? 333 : 100)));
    });

    private static void Swap(UIElement from, UIElement to, Action<Compositor, UIElement, bool> animate)
    {
        if (from == to) return;
        to.Visibility = Visibility.Visible;
        to.IsHitTestVisible = true;
        to.UpdateLayout(); // 第一次露面的先排好版，动画从第一帧就是完整的画面
        from.IsHitTestVisible = false; // 正在离开的不再接手指；途中又换回来时上面会还原
        var compositor = ElementCompositionPreview.GetElementVisual(to).Compositor;
        ElementCompositionPreview.SetIsTranslationEnabled(from, true);
        ElementCompositionPreview.SetIsTranslationEnabled(to, true);
        var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        animate(compositor, from, false);
        animate(compositor, to, true);
        batch.Completed += (_, _) => { if (!from.IsHitTestVisible) from.Visibility = Visibility.Collapsed; };
        batch.End();
    }

    private static Vector3KeyFrameAnimation Vector(Compositor compositor, string target, Vector3 start, Vector3 end, CompositionEasingFunction ease, TimeSpan time)
    {
        var animation = compositor.CreateVector3KeyFrameAnimation();
        animation.InsertKeyFrame(0, start);
        animation.InsertKeyFrame(1, end, ease);
        (animation.Target, animation.Duration) = (target, Allowed(time));
        return animation;
    }

    private static ScalarKeyFrameAnimation Fade(Compositor compositor, bool entering, CompositionEasingFunction ease, TimeSpan time)
    {
        var animation = compositor.CreateScalarKeyFrameAnimation();
        animation.InsertKeyFrame(0, entering ? 0 : 1);
        animation.InsertKeyFrame(1, entering ? 1 : 0, ease);
        (animation.Target, animation.Duration) = ("Opacity", Allowed(time));
        return animation;
    }

    private static readonly Windows.UI.ViewManagement.UISettings s_system = new();

    /// <summary>Windows 里关了“动画效果”时一步到位。</summary>
    private static TimeSpan Allowed(TimeSpan time) => s_system.AnimationsEnabled ? time : TimeSpan.FromMilliseconds(1);
}
