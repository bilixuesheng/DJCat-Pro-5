using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.EmphasisExtras;
using Markdig.Extensions.Tables;
using Markdig.Helpers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MarkdigBlock = Markdig.Syntax.Block;

namespace DJCat.Core.Markdown;

/// <summary>
/// 把正文读成一块一块的内容，投送和更新日志共用。照 CommonMark 加表格和删除线，四处有意与 GitHub 不同，见 docs/adr/0015：
/// 单个换行就换行；只隔空行的引用并成一块；认本机盘符路径的图片；图片单独占一行。
/// </summary>
public static partial class MarkdownReader
{
    private const int MaxPictures = 8;

    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UsePipeTables(new() { UseHeaderForColumnCount = true }).UseEmphasisExtras(EmphasisExtraOptions.Strikethrough).Build();

    public static Block[] Read(string text) => new Document().Blocks(Markdig.Markdown.Parse(WithTablesApart(LocalPicture().Replace(text.ReplaceLineEndings("\n"), Wrap)), Pipeline));

    // 本机图片路径常带空格（「作业 1.png」）或「复制为路径」留下的双引号，照 CommonMark 都不算图片。
    // 解析前把这类盘符路径包进 <>。代码块和行内代码原样留着。
    [GeneratedRegex("""
        (?<code>^(?<fence>`{3,}|~{3,})[^\n]*\n.*?^\k<fence>[^\n]*$|(?<ticks>`+).+?\k<ticks>)|(?<open>!\[[^\]\n]*\]\()\s*"?(?<path>(?:file:///)?[A-Za-z]:[\\/][^\n<>"]*?\.(?:png|jpe?g|gif|bmp|webp|ico|svg|tiff?))"?\s*\)
        """, RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex LocalPicture();

    // <> 里的反斜杠仍是转义符，「D:\(1)班」会丢掉 \，所以每个都写成两个。
    private static string Wrap(Match m) => m.Groups["code"].Success ? m.Value : $"{m.Groups["open"].Value}<{m.Groups["path"].Value.Replace(@"\", @"\\")}>)";

    [GeneratedRegex(@"^[ \t>]*\|?[ \t]*:?-+:?[ \t]*(\|[ \t]*:?-+:?[ \t]*)*\|?[ \t]*$")]
    private static partial Regex TableRule();

    [GeneratedRegex(@"^[ \t>]*(`{3,}|~{3,})")]
    private static partial Regex Fence();

    /// <summary>表格上下紧挨着文字也认（「作业：」下一行就是表头）：Markdig 要各空一行，这里替它空出来。</summary>
    private static string WithTablesApart(string text)
    {
        if (!text.Contains('|')) return text;
        var lines = text.Split('\n');
        var result = new List<string>(lines.Length + 4);
        string? fence = null;
        var inTable = false;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var content = line.TrimStart(' ', '\t', '>');
            if (fence is null && content.Length > 0)
            {
                var starts = !inTable && line.Contains('|') && i + 1 < lines.Length && TableRule().IsMatch(lines[i + 1]);
                var ends = inTable && !line.Contains('|');
                if ((starts && i > 0) || ends) result.Add(line[..^content.Length]);
                inTable = starts || (inTable && !ends);
            }
            else inTable = false;
            if (Fence().Match(line) is { Success: true } mark) fence = fence is null ? mark.Groups[1].Value : mark.Groups[1].Value.StartsWith(fence) ? null : fence;
            result.Add(line);
        }
        return string.Join('\n', result);
    }

    [GeneratedRegex(@"^\s*\[!(NOTE|TIP|IMPORTANT|WARNING|CAUTION)\]\s*")]
    private static partial Regex AlertMarker();

    [GeneratedRegex(@"^\s*\[([ xX])\]\s+")]
    private static partial Regex TaskMarker();

    private sealed class Document
    {
        private int _pictures;

        public Block[] Blocks(IEnumerable<MarkdigBlock> nodes)
        {
            var blocks = new List<Block>();
            var wasQuote = false;
            foreach (var node in nodes)
            {
                if (node is Markdig.Syntax.QuoteBlock quote)
                {
                    // 空行会结束引用，而写 Alert 时每行之间常空一行：并入上一块，遇到新的 [!KIND] 才另起。
                    var alert = AlertOf(quote);
                    if (wasQuote && alert is null) blocks[^1] = Extended((QuoteBlock)blocks[^1], Blocks(quote));
                    else blocks.Add(new QuoteBlock(alert, alert is null ? Blocks(quote) : Unmarked(Blocks(quote), AlertMarker())));
                    wasQuote = true;
                    continue;
                }
                wasQuote = false;
                Add(blocks, node);
            }
            return blocks.ToArray();
        }

        private static QuoteBlock Extended(QuoteBlock quote, Block[] more) => quote with { Blocks = [.. quote.Blocks, .. more] };

        private void Add(List<Block> blocks, MarkdigBlock node)
        {
            switch (node)
            {
                case HeadingBlock heading:
                    blocks.Add(new ProseBlock(InlineReader.Runs(heading.Inline), heading.Level));
                    break;
                case ParagraphBlock paragraph:
                    AddParagraph(blocks, paragraph);
                    break;
                case Markdig.Syntax.CodeBlock code:
                    var info = code is FencedCodeBlock fence ? (fence.Info ?? "") : "";
                    blocks.Add(new CodeBlock(code.Lines.ToString(), info));
                    break;
                case Markdig.Syntax.ListBlock list:
                    blocks.Add(ReadList(list));
                    break;
                case Table table:
                    blocks.Add(ReadTable(table));
                    break;
                case ThematicBreakBlock:
                    blocks.Add(new RuleBlock());
                    break;
                case HtmlBlock html: // 不解释 HTML，原样显示
                    blocks.Add(new ProseBlock([new(html.Lines.ToString())]));
                    break;
            }
        }

        /// <summary>图片和文字写在同一行时，图片单独占一行，前后的文字各成一段。</summary>
        private void AddParagraph(List<Block> blocks, ParagraphBlock paragraph)
        {
            if (paragraph.Inline is not { } inlines) return;
            if (!inlines.Any(InlineReader.IsPicture))
            {
                blocks.Add(new ProseBlock(InlineReader.Runs(inlines)));
                return;
            }
            var text = new List<Inline>();
            void Flush()
            {
                var runs = InlineReader.Trimmed(InlineReader.Runs(text));
                if (runs.Length > 0) blocks.Add(new ProseBlock(runs));
                text.Clear();
            }
            foreach (var inline in inlines)
            {
                if (!InlineReader.IsPicture(inline))
                {
                    text.Add(inline);
                    continue;
                }
                Flush();
                var picture = (LinkInline)inline;
                var alt = InlineReader.PlainText(picture);
                blocks.Add(++_pictures > MaxPictures ? new ProseBlock([new($"[图片过多：{(alt.Length > 0 ? alt : "未命名图片")}]")]) : new PictureBlock(picture.Url ?? "", alt));
            }
            Flush();
        }

        private ListBlock ReadList(Markdig.Syntax.ListBlock list)
        {
            var number = list.IsOrdered && int.TryParse(list.OrderedStart, out var start) ? start : 1;
            return new(list.Cast<ListItemBlock>().Select(item =>
            {
                var blocks = Blocks(item);
                if (TaskMarker().Match(LeadingText(item)) is { Success: true } task)
                    return new ListItem(Unmarked(blocks, TaskMarker()), Checked: task.Groups[1].Value != " ");
                return list.IsOrdered ? new ListItem(blocks, number++) : new ListItem(blocks);
            }).ToArray());
        }

        private static TableBlock ReadTable(Table table)
        {
            var columns = ((TableRow)table[0]).Count;
            var rows = table.Cast<TableRow>().Select(row => Enumerable.Range(0, columns).Select(i =>
                i < row.Count && ((TableCell)row[i]) is [ParagraphBlock { Inline: { } inlines }, ..] ? Cell(InlineReader.Runs(inlines)) : Array.Empty<TextRun>()).ToArray()).ToArray();
            var aligns = Enumerable.Range(0, columns).Select(i => i < table.ColumnDefinitions.Count ? table.ColumnDefinitions[i].Alignment switch
            {
                TableColumnAlign.Center => ColumnAlign.Center,
                TableColumnAlign.Right => ColumnAlign.Right,
                _ => ColumnAlign.Left,
            } : ColumnAlign.Left).ToArray();
            return new(rows, aligns);

            // 表格里的竖线要写成 \|，代码里的也一样。
            static TextRun[] Cell(TextRun[] runs) => runs.Select(r => r.Styles.HasFlag(TextStyles.Code) ? r with { Text = r.Text.Replace(@"\|", "|") } : r).ToArray();
        }

        /// <summary>第一段开头的字，用来认 <c>[!NOTE]</c> 和 <c>[x]</c>。</summary>
        private static string LeadingText(ContainerBlock container)
        {
            var paragraph = container.OfType<ParagraphBlock>().FirstOrDefault();
            return string.Concat((paragraph?.Inline?.TakeWhile(i => i is LiteralInline) ?? Enumerable.Empty<Inline>()).Cast<LiteralInline>().Select(l => l.Content.ToString()));
        }

        private static string? AlertOf(Markdig.Syntax.QuoteBlock quote) =>
            AlertMarker().Match(LeadingText(quote)) is { Success: true } m ? m.Groups[1].Value.ToLowerInvariant() : null;

        /// <summary>去掉第一段开头的标记；只剩标记的那段整段不要。</summary>
        private static Block[] Unmarked(Block[] blocks, Regex marker)
        {
            if (blocks is not [ProseBlock { Heading: 0, Runs: [var first, ..] } text, ..]) return blocks;
            var rest = marker.Replace(first.Text, "", 1);
            TextRun[] runs = rest.Length > 0 ? [first with { Text = rest }, .. text.Runs[1..]] : text.Runs[1..];
            return runs.Length > 0 ? [text with { Runs = runs }, .. blocks[1..]] : blocks[1..];
        }
    }
}
