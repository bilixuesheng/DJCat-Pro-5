using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Markdig.Syntax.Inlines;

namespace DJCat.Core.Markdown;

/// <summary>把一行里的强调、代码、链接这些铺平成一段一段的字。</summary>
internal static partial class InlineReader
{
    private static readonly Lazy<Dictionary<string, string>> Emoji = new(() =>
    {
        using var reader = new StreamReader(typeof(InlineReader).Assembly.GetManifestResourceStream("emoji.txt")!, Encoding.UTF8);
        return reader.ReadToEnd().ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split('\t')).ToDictionary(p => p[0], p => p[1]);
    });

    public static bool IsPicture(Inline inline) => inline is LinkInline { IsImage: true };

    public static TextRun[] Runs(IEnumerable<Inline>? inlines)
    {
        var runs = new List<TextRun>();
        foreach (var inline in inlines ?? Enumerable.Empty<Inline>()) Append(runs, inline, TextStyles.None, null);
        return Linked(runs);
    }

    private static void Append(List<TextRun> runs, Inline inline, TextStyles styles, string? link)
    {
        switch (inline)
        {
            case LiteralInline literal:
                Add(runs, new(literal.Content.ToString(), styles, link));
                break;
            case LineBreakInline: // 只隔一个换行也换行，不照 CommonMark 并成一行
                Add(runs, new("\n", styles, link));
                break;
            case CodeInline code:
                Add(runs, new(code.Content, styles | TextStyles.Code, link));
                break;
            case HtmlEntityInline entity:
                Add(runs, new(entity.Transcoded.ToString(), styles, link));
                break;
            case HtmlInline html: // 不解释 HTML，原样显示
                Add(runs, new(html.Tag, styles, link));
                break;
            case AutolinkInline auto:
                Add(runs, new(auto.Url, styles, auto.IsEmail ? "mailto:" + auto.Url : auto.Url));
                break;
            case LinkInline { IsImage: true } picture: // 夹在链接或强调里的图片只写说明
                if (PlainText(picture) is { Length: > 0 } alt) Add(runs, new($"[{alt}]", styles, link));
                break;
            case EmphasisInline emphasis:
                var style = emphasis.DelimiterChar == '~' ? TextStyles.Strike : emphasis.DelimiterCount == 2 ? TextStyles.Bold : TextStyles.Italic;
                foreach (var child in emphasis) Append(runs, child, styles | style, link);
                break;
            case LinkInline target:
                foreach (var child in target) Append(runs, child, styles, target.Url ?? "");
                break;
            case ContainerInline container:
                foreach (var child in container) Append(runs, child, styles, link);
                break;
        }
    }

    private static void Add(List<TextRun> runs, TextRun run)
    {
        if (run.Text.Length == 0) return;
        if (runs.Count > 0 && runs[^1] is var last && last.Styles == run.Styles && last.Link == run.Link) runs[^1] = last with { Text = last.Text + run.Text };
        else runs.Add(run);
    }

    /// <summary>直接写在正文里的网址也能点，表情短代码换成表情；代码里的都不动。</summary>
    private static TextRun[] Linked(List<TextRun> runs)
    {
        var result = new List<TextRun>();
        foreach (var run in runs)
        {
            if (run.Styles.HasFlag(TextStyles.Code)) Add(result, run);
            else if (run.Link is not null) Add(result, run with { Text = WithEmoji(run.Text) });
            else
            {
                var at = 0;
                foreach (var (start, length, url) in WebLinks.Find(run.Text))
                {
                    Add(result, run with { Text = WithEmoji(run.Text[at..start]) });
                    Add(result, run with { Text = run.Text.Substring(start, length), Link = url });
                    at = start + length;
                }
                Add(result, run with { Text = WithEmoji(run.Text[at..]) });
            }
        }
        return result.ToArray();
    }

    [GeneratedRegex(@":([\w\-&.’”“()!#*+,/«»]+):")]
    private static partial Regex ShortCode();

    private static string WithEmoji(string text) => text.Contains(':') ? ShortCode().Replace(text, m => Emoji.Value.GetValueOrDefault(m.Groups[1].Value, m.Value)) : text;

    public static string PlainText(ContainerInline container)
    {
        var runs = new List<TextRun>();
        foreach (var inline in container) Append(runs, inline, TextStyles.None, null);
        return string.Concat(runs.Select(r => r.Text));
    }

    /// <summary>去掉开头和结尾的空白和换行。</summary>
    public static TextRun[] Trimmed(TextRun[] runs)
    {
        var list = runs.ToList();
        while (list.Count > 0 && list[0].Text.TrimStart() is var text && text != list[0].Text) Replace(0, text);
        while (list.Count > 0 && list[^1].Text.TrimEnd() is var text && text != list[^1].Text) Replace(list.Count - 1, text);
        return list.ToArray();

        void Replace(int at, string text)
        {
            if (text.Length == 0) list.RemoveAt(at);
            else list[at] = list[at] with { Text = text };
        }
    }
}
