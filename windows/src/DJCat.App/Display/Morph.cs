using System.Numerics;
using DJCat.Core.Display;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace DJCat.App.Display;

/// <summary>卡片某一刻的外形。</summary>
internal readonly record struct CardShape(Box Box, double Radius, double Shadow, double Opacity);

/// <summary>
/// 卡片从一种外形变到另一种。位置、大小、圆角、阴影和两张面的交叉淡入都由合成器按同一个进度算，界面线程忙的时候动画也不掉帧。
/// </summary>
internal sealed class Morph
{
    private const float ShadowMargin = 24, ShadowInset = 56, ShadowPixels = 3; // Assets/shadow.png：逻辑像素的外扩、九宫格边长和图的倍率

    private const string X = "Lerp(m.From.X, m.To.X, m.T)", Y = "Lerp(m.From.Y, m.To.Y, m.T)";
    private const string W = "Lerp(m.From.Z, m.To.Z, m.T)", H = "Lerp(m.From.W, m.To.W, m.T)";
    private const string Radius = $"Min(Lerp(m.Radius.X, m.Radius.Y, m.T), Min({W}, {H}) / 2)";
    private const string Cover = $"Max({W} / size.X, {H} / size.Y)";

    private readonly Compositor _compositor;
    private readonly CompositionPropertySet _m;
    private readonly UIElement _mover;
    private readonly Visual _clipper;
    private readonly CompositionGeometricClip _clip;
    private readonly SpriteVisual _shadow;
    private readonly LoadedImageSurface _shadowPicture = LoadedImageSurface.StartLoadFromUri(new Uri("ms-appx:///Assets/shadow.png")); // 没人拿着的会被回收，读到一半就没了
    private readonly ExpressionAnimation _move;
    private readonly List<(UIElement Element, ExpressionAnimation Animation)> _faces = [];

    /// <param name="mover">带着整张卡片移动，左上角在舞台原点。</param>
    /// <param name="shadowHost">卡片后面放阴影的空元素，在 <paramref name="mover"/> 里。</param>
    /// <param name="clipper">装着面的元素，在 <paramref name="mover"/> 里，动画期间按卡片的外形裁。</param>
    public Morph(UIElement mover, UIElement shadowHost, UIElement clipper)
    {
        (_mover, _clipper) = (mover, ElementCompositionPreview.GetElementVisual(clipper));
        _compositor = _clipper.Compositor;
        _m = _compositor.CreatePropertySet();
        _m.InsertScalar("T", 1);
        _m.InsertScalar("Drawn", 0);
        Insert(default, default); // 表达式用到的值要先在，否则一启动就报参数错误
        _move = Expression($"Vector3({X}, {Y}, 0)", "Translation");

        // RectangleClip 的圆角不接受动画，几何裁剪的可以。
        var outline = _compositor.CreateRoundedRectangleGeometry();
        outline.StartAnimation("Size", Expression($"Vector2({W}, {H})"));
        outline.StartAnimation("CornerRadius", Expression($"Vector2({Radius}, {Radius})"));
        _clip = _compositor.CreateGeometricClip(outline);

        var picture = _compositor.CreateSurfaceBrush(_shadowPicture);
        picture.Stretch = CompositionStretch.Fill;
        var nine = _compositor.CreateNineGridBrush();
        nine.Source = picture;
        nine.SetInsets(ShadowInset * ShadowPixels);
        nine.SetInsetScales(1 / ShadowPixels);
        nine.IsCenterHollow = true; // 半透明的卡片底下不再垫一层黑
        _shadow = _compositor.CreateSpriteVisual();
        _shadow.Brush = nine;
        _shadow.Offset = new(-ShadowMargin, -ShadowMargin, 0);
        _shadow.StartAnimation("Size", Expression($"Vector2({W} + {2 * ShadowMargin}, {H} + {2 * ShadowMargin})"));
        _shadow.StartAnimation("Opacity", Expression("Lerp(m.Shadow.X, m.Shadow.Y, m.T)"));
        ElementCompositionPreview.SetElementChildVisual(shadowHost, _shadow);
    }

    /// <summary>不动画，直接是这个外形。</summary>
    /// <param name="round">按圆角裁里面的面；面自己有圆角时不裁，拖动缩放时就不会和布局差一帧。</param>
    public void Rest(CardShape shape, bool round)
    {
        foreach (var (element, animation) in _faces) element.StopAnimation(animation);
        _faces.Clear();
        _mover.StopAnimation(_move);
        _clipper.StopAnimation("Opacity");
        Insert(shape, shape);
        _m.StopAnimation("T");
        _m.InsertScalar("T", 1);
        _mover.Translation = new((float)shape.Box.X, (float)shape.Box.Y, 0);
        _clipper.Opacity = (float)shape.Opacity;
        _clipper.Clip = round ? _clip : null;
    }

    /// <summary>
    /// 动画要用的裁剪和阴影先用看不出来的样子画上，等合成器真的画过一遍。数界面线程的帧数不算：合成器第一次画它们会停顿，
    /// 停得比动画还长的时候，中间几帧就全没了。
    /// </summary>
    public Task Prepare(CardShape start)
    {
        var drawn = start with { Radius = Math.Max(start.Radius, 0.1), Shadow = Math.Max(start.Shadow, 1 / 256.0) }; // 没有圆角的按矩形裁，完全透明的不画
        Insert(drawn, drawn);
        _clipper.Clip = _clip;
        var blink = _compositor.CreateScalarKeyFrameAnimation(); // 走完就是画过了
        blink.Duration = TimeSpan.FromMilliseconds(1);
        blink.InsertKeyFrame(0, 0);
        blink.InsertKeyFrame(1, 1);
        return Play("Drawn", blink);
    }

    /// <summary>变过去，走完时外形停在终点；调用方接着用 <see cref="Rest"/> 收尾。两张面都已经排好版；<paramref name="to"/> 叠在上面淡入。</summary>
    public Task Start(CardShape start, Face from, CardShape end, Face to, TimeSpan duration, bool slowAtBothEnds)
    {
        _m.InsertScalar("T", 0);
        Insert(start, end);
        _clipper.Clip = _clip;
        _clipper.StartAnimation("Opacity", Expression("Lerp(m.Opacity.X, m.Opacity.Y, m.T)"));
        _mover.StartAnimation(_move);
        Attach(from);
        Attach(to);
        Animate(to.Element, "m.T", "Opacity");

        // 这两条贝塞尔曲线恰好等于 OutCubic 和 InCubic。
        var easeOut = _compositor.CreateCubicBezierEasingFunction(new(1 / 3f, 1), new(2 / 3f, 1));
        var easeIn = _compositor.CreateCubicBezierEasingFunction(new(1 / 3f, 0), new(2 / 3f, 0));
        var progress = _compositor.CreateScalarKeyFrameAnimation();
        progress.Duration = duration;
        progress.InsertKeyFrame(0, 0);
        if (slowAtBothEnds) progress.InsertKeyFrame(0.5f, 0.5f, easeIn);
        progress.InsertKeyFrame(1, 1, easeOut);
        return Play("T", progress);
    }

    private Task Play(string property, CompositionAnimation animation)
    {
        var ended = new TaskCompletionSource();
        var batch = _compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        batch.Completed += (_, _) => ended.SetResult();
        _m.StartAnimation(property, animation);
        batch.End();
        return ended.Task;
    }

    /// <summary>一张面：排好版的元素和它的尺寸。会缩放的铺满卡片再居中；不缩放的（Floating Button）只居中。</summary>
    internal readonly record struct Face(UIElement Element, double Width, double Height, bool Scales);

    private void Attach(Face face)
    {
        var size = new Vector2((float)face.Width, (float)face.Height);
        if (face.Scales) Animate(face.Element, $"Vector3({Cover}, {Cover}, 1)", "Scale", size);
        var scale = face.Scales ? Cover : "1";
        Animate(face.Element, $"Vector3(({W} - size.X * {scale}) / 2, ({H} - size.Y * {scale}) / 2, 0)", "Translation", size);
    }

    private void Animate(UIElement element, string expression, string target, Vector2? size = null)
    {
        var animation = Expression(expression, target);
        if (size is { } s) animation.SetVector2Parameter("size", s);
        element.StartAnimation(animation);
        _faces.Add((element, animation));
    }

    private ExpressionAnimation Expression(string text, string? target = null)
    {
        var expression = _compositor.CreateExpressionAnimation(text);
        expression.SetReferenceParameter("m", _m);
        if (target is not null) expression.Target = target;
        return expression;
    }

    private void Insert(CardShape from, CardShape to)
    {
        _m.InsertVector4("From", Vector(from.Box));
        _m.InsertVector4("To", Vector(to.Box));
        _m.InsertVector2("Radius", new((float)from.Radius, (float)to.Radius));
        _m.InsertVector2("Shadow", new((float)from.Shadow, (float)to.Shadow));
        _m.InsertVector2("Opacity", new((float)from.Opacity, (float)to.Opacity));

        static Vector4 Vector(Box b) => new((float)b.X, (float)b.Y, (float)b.Width, (float)b.Height);
    }
}
