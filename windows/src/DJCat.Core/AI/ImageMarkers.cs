using System.Text.RegularExpressions;
using DJCat.Core.Markdown;

namespace DJCat.Core.AI;

/// <summary>
/// 要整理的正文里的图片。发出去之前每张换成【图N】（Image Marker），图片按编号附在后面，整理完再换回原样，路径不发到服务端；理由见 docs/adr/0016。
/// </summary>
public sealed partial class ImageMarkers
{
    /// <summary>一次最多看几张。</summary>
    public const int Most = 5;
    public const string TooMany = "AI 整理一次最多看 5 张图片，请删掉多余的图片后再整理";

    // 老师自己写的「【图1】」不能被当成标记：正文里已有的样式不用。
    private static readonly string[] Styles = ["【图{0}】", "〔图{0}〕", "〖图{0}〗", "【图片{0}】"];
    private readonly string[] _pictures;
    private readonly string _style;

    public ImageMarkers(string text)
    {
        _pictures = [.. Picture().Matches(text).Select(m => m.Value)];
        _style = Styles.FirstOrDefault(style => !Enumerable.Range(1, _pictures.Length).Any(n => text.Contains(string.Format(style, n)))) ?? Styles[^1];
        var number = 0;
        Text = Picture().Replace(text, _ => string.Format(_style, ++number));
    }

    /// <summary>图片都换成标记的正文。</summary>
    public string Text { get; }

    /// <summary>每张图的标记和它的地址；地址读不出来的是空串。</summary>
    public IEnumerable<(string Marker, string Source)> Pictures =>
        _pictures.Select((markdown, i) => (string.Format(_style, i + 1), MarkdownReader.Read(markdown).OfType<PictureBlock>().FirstOrDefault()?.Source ?? ""));

    public static int Count(string text) => Picture().Count(text);

    /// <summary>换回原来的图。没写回来的标记就是不显示那张图：多半是把图里的作业写成了文字。</summary>
    public string Restore(string text)
    {
        for (var i = 0; i < _pictures.Length; i++)
        {
            // 被包上加粗或斜体的标记整个换掉，否则图片落在强调里只剩说明文字。
            var marker = new Regex($@"(\*\*\*|___|\*\*|__|~~|\*|_)?{Regex.Escape(string.Format(_style, i + 1))}(?(1)\1)");
            var picture = _pictures[i];
            text = marker.Replace(marker.Replace(text, _ => picture, 1), "");
        }
        return text;
    }

    [GeneratedRegex(@"!\[[^\]\n]*\]\((?:<[^>\n]*>|[^()\n]*(?:\([^()\n]*\)[^()\n]*)*)\)")]
    private static partial Regex Picture();
}
