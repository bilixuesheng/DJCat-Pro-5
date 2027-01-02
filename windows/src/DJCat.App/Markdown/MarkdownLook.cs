using DJCat.App.Shell;
using DJCat.Core.Markdown;
using DJCat.Core.Theming;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.UI.Text;

namespace DJCat.App.Markdown;

/// <summary>正文的字号、间距和颜色，照 Pro 5（GitHub 的配色）。</summary>
/// <param name="large">投送用的大字；背景是投送窗口自己的，所以底色都是半透明的。</param>
internal sealed class MarkdownLook(bool large, bool dark)
{
    public static readonly FontFamily Code = new("Consolas");

    /// <summary>圆点是生成的符号，不跟用户选的字体走，大小和高低才不变。</summary>
    public static readonly FontFamily Bullet = new("Segoe UI, Microsoft YaHei");

    // 正文和一到六级标题。大字照 Pro 5 的磅数换算成逻辑像素。
    private static readonly double[] s_large = [34.67, 65.33, 48, 38.67, 34.67, 30.67, 28], s_small = [16, 30, 22, 18, 16, 14, 13];

    public bool Large => large;
    public double Body => Size(0);
    public double Size(int heading) => (large ? s_large : s_small)[heading];
    public double LabelSize => large ? 25.33 : 12;
    public double BlockSpacing => large ? 0 : 12;
    public Thickness Padding => new(0, 0, large ? 0 : 16, 0); // 更新日志的右边是滚动条

    /// <summary>大字的行距与纯文本投送相同。</summary>
    public double LineHeight(double size) => large ? Math.Round(size * 1.27) : 0;

    public Brush Border { get; } = large ? Solid(dark, 0x40000000, 0x40ffffff) : Solid(dark, 0xffd0d7de, 0xff30363d);
    public Brush Muted { get; } = Solid(dark, 0xff59636e, 0xff8b949e);
    public Brush CodeFill { get; } = large ? Solid(dark, 0x0f000000, 0x47000000) : Solid(dark, 0xfff6f8fa, 0xff161b22);
    public Brush RowFill { get; } = large ? Solid(dark, 0x0a000000, 0x2e000000) : Solid(dark, 0xfff6f8fa, 0xff161b22);
    public Brush InlineCodeFill { get; } = Solid(dark, 0xffeaeef2, 0xff343941);
    public Brush InlineCodeText { get; } = Solid(dark, 0xff1f2328, 0xffe6edf3);
    public Brush Rule { get; } = large ? Solid(dark, 0x73000000, 0x73ffffff) : Solid(dark, 0xffd0d7de, 0xff30363d);

    public Brush Alert(string kind) => kind switch
    {
        "note" => Solid(dark, 0xff0969da, 0xff2f81f7),
        "tip" => Solid(dark, 0xff1a7f37, 0xff3fb950),
        "important" => Solid(dark, 0xff8250df, 0xffa371f7),
        "warning" => Solid(dark, 0xff9a6700, 0xffd29922),
        _ => Solid(dark, 0xffcf222e, 0xfff85149),
    };

    public IReadOnlyList<(string Text, Argb? Color)> Highlight(CodeBlock code) => CodeHighlight.Read(code.Text, code.Language, dark);

    /// <summary>一段文字：加粗、斜体、删除线、行内代码和链接。</summary>
    public TextBlock Text(TextRun[] runs, int heading = 0, Brush? brush = null, FontWeight? weight = null)
    {
        var size = Size(heading);
        var text = Text(size, heading == 6 ? Muted : brush);
        if ((weight ?? (heading > 0 ? FontWeights.SemiBold : (FontWeight?)null)) is { } bold) text.FontWeight = bold;
        TextHighlighter? code = null;
        var at = 0;
        foreach (var run in runs)
        {
            var piece = new Run { Text = run.Text };
            if (run.Styles.HasFlag(TextStyles.Bold)) piece.FontWeight = FontWeights.Bold;
            if (run.Styles.HasFlag(TextStyles.Italic)) piece.FontStyle = FontStyle.Italic;
            if (run.Styles.HasFlag(TextStyles.Strike)) piece.TextDecorations = TextDecorations.Strikethrough;
            if (run.Styles.HasFlag(TextStyles.Code))
            {
                piece.FontFamily = Code;
                if (code is null) text.TextHighlighters.Add(code = new() { Background = InlineCodeFill, Foreground = InlineCodeText });
                code.Ranges.Add(new TextRange(at, run.Text.Length));
            }
            at += run.Text.Length;
            if (Uri.TryCreate(run.Link, UriKind.Absolute, out var link) && link.Scheme is "http" or "https") text.Inlines.Add(new Hyperlink { NavigateUri = link, Inlines = { piece } });
            else text.Inlines.Add(piece);
        }
        return text;
    }

    /// <summary>一行这么大的字，按正文的行距排。</summary>
    public TextBlock Text(double size, Brush? brush = null)
    {
        var text = new TextBlock { FontSize = size, TextWrapping = TextWrapping.Wrap };
        if (large) (text.LineHeight, text.LineStackingStrategy) = (LineHeight(size), LineStackingStrategy.BlockLineHeight);
        if (brush is not null) text.Foreground = brush;
        return text;
    }

    private static SolidColorBrush Solid(bool dark, uint light, uint night)
    {
        var argb = dark ? night : light;
        return new(new Argb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb).ToColor());
    }
}
