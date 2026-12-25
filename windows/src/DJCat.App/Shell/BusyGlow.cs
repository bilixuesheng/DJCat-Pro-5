using System.Globalization;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace DJCat.App.Shell;

/// <summary>
/// AI 整理期间环绕输入框的彩色光带。样子照 Pro 5（docs/adr/0002），画法不同：形状是三张九宫格遮罩（tools/make_glow.py），
/// 颜色由合成器每帧按时间算，界面线程忙着往输入框里写字时光带也不停。
/// </summary>
internal sealed class BusyGlow
{
    private const float Margin = 34, Inset = 56, Strip = Inset; // 与 tools/make_glow.py 相同，逻辑像素；上下两条占满四角，左右两条接在中间
    private const float Breath = 0.12f;
    private const int Across = 21, Down = 9; // 横边、竖边各有几个色标；横边是单数，底边中点正好有一个

    private static readonly float[] BandAt = [0, 0.22f, 0.44f, 0.62f, 0.82f, 1];
    private static readonly Vector3[] Dark = [new(10, 132, 255), new(94, 92, 230), new(191, 90, 242), new(255, 45, 146), new(255, 159, 10), new(10, 132, 255)];
    // 浅色背景上没有比白更亮的余地，靠更浓更暗的颜色显形：饱和度乘 1.3，明度乘 0.68。
    private static readonly Vector3[] Light = [new(0, 86, 173), new(36, 34, 156), new(119, 30, 165), new(173, 0, 83), new(173, 105, 0), new(0, 86, 173)];

    private readonly FrameworkElement _host;
    private Run? _run;

    /// <param name="host">盖住输入框、大小相同、不接收输入的空元素；它的外面要留出 34 像素给光晕。</param>
    public BusyGlow(FrameworkElement host)
    {
        _host = host;
        _host.SizeChanged += (_, _) => _run?.Arrange(_host.ActualSize);
        _host.ActualThemeChanged += (_, _) => _run?.Paint(Colors);
    }

    private Vector3[] Colors => _host.ActualTheme == ElementTheme.Dark ? Dark : Light;

    public void Start()
    {
        _run = new(ElementCompositionPreview.GetElementVisual(_host).Compositor);
        _run.Paint(Colors);
        _run.Arrange(_host.ActualSize);
        ElementCompositionPreview.SetElementChildVisual(_host, _run.Root); // 正在淡出的上一轮随它换掉
        _run.Begin();
    }

    public void Stop()
    {
        if (_run is not { } run) return;
        _run = null;
        run.FadeOut(() =>
        {
            if (_run is null) ElementCompositionPreview.SetElementChildVisual(_host, null);
        });
    }

    private sealed class Run
    {
        private readonly Compositor _compositor;
        private readonly CompositionPropertySet _m;
        private readonly Side[] _sides;
        private readonly List<LoadedImageSurface> _pictures = []; // 没人拿着的会被回收，读到一半就没了

        public ContainerVisual Root { get; }

        public Run(Compositor compositor)
        {
            _compositor = compositor;
            _m = compositor.CreatePropertySet();
            _m.InsertScalar("Time", 0);
            _m.InsertScalar("Grown", 0);
            for (var i = 0; i < Dark.Length; i++) _m.InsertVector3($"Band{i}", default);

            Root = compositor.CreateContainerVisual();
            CompositionBrush halo = Mask("glow", 2), breath = Mask("glow-breath", 2), edge = Mask("glow-edge", 3);
            _sides = [.. Enumerable.Range(0, 4).Select(i => new Side(this, i, halo, breath, edge))];
        }

        public void Paint(Vector3[] colors)
        {
            for (var i = 0; i < colors.Length; i++) _m.InsertVector3($"Band{i}", colors[i]);
        }

        public void Arrange(Vector2 box)
        {
            var size = box + new Vector2(2 * Margin);
            if (size.X <= 2 * Inset || size.Y <= 2 * Inset) return; // 还没排版
            // 沿周长的位置：0 是底边中点，经右边、上边、左边绕回来。四角那一段不计长度，上下两条在那里保持同一个颜色，与左右两条接得上。
            float width = size.X - 2 * Strip, height = size.Y - 2 * Strip, perimeter = 2 * (width + height);
            float half = width / 2 / perimeter, w = width / perimeter, h = height / perimeter;
            _sides[0].Arrange(size, new(0, 0, 0, size.Y - Strip), new(half + h + w, -w));
            _sides[1].Arrange(size, new(0, size.Y - Strip, 0, 0), new(1 - half, w));
            _sides[2].Arrange(size, new(0, Strip, size.X - Strip, Strip), new(half + h + w, h));
            _sides[3].Arrange(size, new(size.X - Strip, Strip, 0, Strip), new(half + h, -h));
        }

        public void Begin()
        {
            const float longest = 3600;
            var time = _compositor.CreateScalarKeyFrameAnimation();
            time.InsertKeyFrame(1, longest, _compositor.CreateLinearEasingFunction());
            time.Duration = TimeSpan.FromSeconds(longest);
            time.IterationBehavior = AnimationIterationBehavior.Forever;
            _m.StartAnimation("Time", time);

            var grow = _compositor.CreateScalarKeyFrameAnimation();
            grow.InsertKeyFrame(1, 1, _compositor.CreateCubicBezierEasingFunction(new(1 / 3f, 1), new(2 / 3f, 1))); // OutCubic
            grow.Duration = TimeSpan.FromMilliseconds(700);
            _m.StartAnimation("Grown", grow);
        }

        public void FadeOut(Action ended)
        {
            var fade = _compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(1, 0, _compositor.CreateCubicBezierEasingFunction(new(1 / 3f, 0), new(2 / 3f, 1 / 3f))); // InQuad
            fade.Duration = TimeSpan.FromMilliseconds(320);
            var batch = _compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
            batch.Completed += (_, _) => ended();
            Root.StartAnimation("Opacity", fade);
            batch.End();
        }

        private CompositionNineGridBrush Mask(string name, float pixels)
        {
            var surface = LoadedImageSurface.StartLoadFromUri(new Uri($"ms-appx:///Assets/{name}.png"));
            _pictures.Add(surface);
            var picture = _compositor.CreateSurfaceBrush(surface);
            picture.Stretch = CompositionStretch.Fill;
            var nine = _compositor.CreateNineGridBrush();
            nine.Source = picture;
            nine.SetInsets(Inset * pixels);
            nine.SetInsetScales(1 / pixels);
            nine.IsCenterHollow = true;
            return nine;
        }

        private ExpressionAnimation Expression(string text)
        {
            var animation = _compositor.CreateExpressionAnimation(text);
            animation.SetReferenceParameter("m", _m);
            return animation;
        }

        /// <summary>光带的一条边：颜色只沿着边变。光晕另带沿周长起伏的亮度，所以和边线各用一把渐变。</summary>
        private sealed class Side
        {
            private readonly Run _run;
            private readonly string _place;
            private readonly bool _isAcross;
            private readonly SpriteVisual[] _layers;
            private readonly InsetClip _clip;
            private readonly CompositionLinearGradientBrush _halo, _edge;

            public Side(Run run, int index, CompositionBrush halo, CompositionBrush breath, CompositionBrush edge)
            {
                var compositor = run._compositor;
                (_run, _place, _isAcross) = (run, $"Side{index}", index < 2);
                run._m.InsertVector2(_place, default);
                (_halo, _edge) = (Gradient(), Gradient());
                _clip = compositor.CreateInsetClip();
                _layers = [Layer(_halo, halo), Layer(_halo, breath), Layer(_edge, edge)];

                // 呼吸同时改浓淡和宽窄：最窄的光晕一直在，上面再叠一层变宽变浓的部分。
                const string wave = "Sin(m.Time * 2 * Pi / 2.6)";
                _layers[1].StartAnimation("Opacity", run.Expression($"0.5 + 0.5 * {wave}"));
                _layers[2].StartAnimation("Opacity", run.Expression(Text($"(1 + {Breath} * {wave}) / {1 + Breath}")));

                var count = _isAcross ? Across : Down;
                for (var i = 0; i < count; i++) AddStop(index * 100 + i, (float)i / (count - 1));
            }

            public void Arrange(Vector2 size, Vector4 clip, Vector2 place)
            {
                _run._m.InsertVector2(_place, place);
                (_clip.LeftInset, _clip.TopInset, _clip.RightInset, _clip.BottomInset) = (clip.X, clip.Y, clip.Z, clip.W);
                foreach (var layer in _layers) layer.Size = size;
                foreach (var gradient in new[] { _halo, _edge })
                {
                    gradient.StartPoint = new(Strip);
                    gradient.EndPoint = _isAcross ? new(size.X - Strip, Strip) : new(Strip, size.Y - Strip);
                }
            }

            private void AddStop(int id, float offset)
            {
                var at = Text($"Mod(m.{_place}.X + {offset} * m.{_place}.Y, 1)");
                // 颜色按时间沿周长流动，一圈 4 秒。
                var phase = $"Mod({at} + m.Time / 4, 1)";
                var color = "m.Band0";
                for (var i = 1; i < BandAt.Length; i++) color = Text($"Lerp({color}, m.Band{i}, Clamp(({phase} - {BandAt[i - 1]}) / {BandAt[i] - BandAt[i - 1]}, 0, 1))");
                var name = $"Color{id}";
                _run._m.InsertVector3(name, default);
                _run._m.StartAnimation(name, _run.Expression(color));

                // 从底边中点长到一整圈，两端渐隐；多伸出一截渐隐的长度，在顶部才是慢慢合拢而不是“啪”地补上。
                var grown = $"Clamp((m.Grown * 0.6 - (0.5 - Abs({at} - 0.5))) / Max(0.001, m.Grown * 0.1), 0, 1)";
                // 两组波反向流动，和颜色互不同步；最暗处也有三成亮，光带始终是连续的一圈。
                var shimmer = $"(0.675 + 0.17875 * Sin(2 * Pi * (2 * {at} + m.Time / 2.9)) + 0.14625 * Sin(2 * Pi * (3 * {at} - m.Time / 4.7) + 1.3))";
                Add(_halo, $"{shimmer} * {grown}");
                Add(_edge, grown);

                void Add(CompositionLinearGradientBrush gradient, string alpha)
                {
                    var stop = _run._compositor.CreateColorGradientStop();
                    stop.Offset = offset;
                    stop.StartAnimation("Color", _run.Expression($"ColorRgb(255 * {alpha}, m.{name}.X, m.{name}.Y, m.{name}.Z)"));
                    gradient.ColorStops.Add(stop);
                }
            }

            private CompositionLinearGradientBrush Gradient()
            {
                var gradient = _run._compositor.CreateLinearGradientBrush();
                gradient.MappingMode = CompositionMappingMode.Absolute;
                return gradient;
            }

            private SpriteVisual Layer(CompositionBrush color, CompositionBrush mask)
            {
                var brush = _run._compositor.CreateMaskBrush();
                (brush.Source, brush.Mask) = (color, mask);
                var layer = _run._compositor.CreateSpriteVisual();
                (layer.Brush, layer.Clip, layer.Offset) = (brush, _clip, new(-Margin, -Margin, 0));
                _run.Root.Children.InsertAtTop(layer);
                return layer;
            }

            private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
        }
    }
}
