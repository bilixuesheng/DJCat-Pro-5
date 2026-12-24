using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;

namespace DJCat.Core.Projection;

/// <summary>
/// 把网页和 Word 粘贴来的图文写成投送用的 Markdown，只留大屏上看得清的：加粗、斜体、列表、表格和图片。
/// 标题写成加粗的一行，链接只留文字。投送里单个换行就是换行（docs/adr/0015），所以从不折行。
/// </summary>
public static partial class RichText
{
    /// <param name="image">把 <c>&lt;img src&gt;</c> 换成写进正文的地址；null 是丢掉这张图。</param>
    /// <returns>里面没有格式时是 null：编辑器自己复制的、VS Code 和聊天软件的文字也带 HTML，转一遍只会把正文里的 Markdown 转义坏。</returns>
    public static string? ToMarkdown(string html, Func<string, string?> image)
    {
        var writer = new Writer(image);
        var markdown = writer.Write(new HtmlParser().ParseDocument(html).Body!);
        return writer.IsRich && markdown.Length > 0 ? markdown : null;
    }

    public static string ImageMarkdown(string address) => NeedsBrackets().IsMatch(address) ? $"![](<{address}>)" : $"![]({address})";

    private readonly record struct Style(bool Bold, bool Italic)
    {
        public bool IsPlain => this == default;
    }

    /// <summary>一段同样样式的字；<paramref name="Image"/> 不是 null 就是一张图。</summary>
    private readonly record struct Piece(string Text, Style Style, string? Image = null);

    private sealed record ListItem(object List, int Indent, string Marker);

    /// <summary>一段字，或者一个 <paramref name="Table"/>；都没有的是分割线。</summary>
    private sealed record Block(List<Piece> Pieces, bool IsHeading = false, ListItem? Item = null, IHtmlTableElement? Table = null);

    // ---- 读：把元素拆成一段一段 ----

    private sealed class Reader(bool isCell)
    {
        private static readonly HashSet<string> Blocks = [.. "address article aside blockquote body center dd details dialog dir div dl dt fieldset figcaption figure footer form h1 h2 h3 h4 h5 h6 header hr li main menu nav ol p pre section summary table ul caption colgroup thead tbody tfoot tr td th".Split(' ')];

        private static readonly HashSet<string> Hidden = [.. "script style title template noscript head object iframe select textarea button".Split(' ')];

        private readonly List<Block> _blocks = [];
        private Block _now = new([]);

        public static List<Block> Read(IElement element, bool isCell, Style style)
        {
            var reader = new Reader(isCell);
            foreach (var child in element.ChildNodes) reader.Visit(child, style, false, null);
            reader.Finish();
            return reader._blocks;
        }

        /// <summary>另起一段；列表项里还没写字的那一段接着用，记号要留给它。</summary>
        private void Begin(bool isHeading = false, ListItem? item = null)
        {
            if (_now is { Pieces.Count: 0, Item: not null } && item is null)
            {
                if (isHeading) _now = _now with { IsHeading = true };
                return;
            }
            Finish();
            _now = new([], isHeading, item);
        }

        private void Finish()
        {
            if (_now.Pieces.Count > 0) _blocks.Add(_now);
            _now = new([]);
        }

        private void Visit(INode node, Style style, bool isPre, (IElement Element, int Indent, int[] Number)? list)
        {
            if (node is IText text)
            {
                Write(text.Data, style, isPre);
                return;
            }
            if (node is not IElement element || Hidden.Contains(element.LocalName)) return;
            var css = element.GetAttribute("style") ?? "";
            if (IsHidden().IsMatch(css)) return;
            style = Styled(element.LocalName, css, style);
            switch (element.LocalName)
            {
                case "br":
                    _now.Pieces.Add(new("\n", style));
                    return;
                case "img":
                    if (element.GetAttribute("src") is { Length: > 0 } source) _now.Pieces.Add(new("", default, source));
                    return;
                case "hr":
                    Finish();
                    _blocks.Add(new([]));
                    return;
                case "table" when !isCell:
                    Finish();
                    _blocks.Add(new([], Table: (IHtmlTableElement)element));
                    return;
                case "ul" or "ol" or "menu" or "dir":
                    list = (element, (list?.Indent ?? 0) + 1, [(element as IHtmlOrderedListElement)?.Start ?? 1]);
                    break;
            }
            if (!Blocks.Contains(element.LocalName))
            {
                foreach (var child in element.ChildNodes) Visit(child, style, isPre, list);
                return;
            }
            if (element.LocalName == "li" && list is var (owner, indent, number) && !isCell) Begin(item: new(owner, indent, owner is IHtmlOrderedListElement ? $"{number[0]++}." : "-"));
            else Begin(element.LocalName is ['h', >= '1' and <= '6']);
            foreach (var child in element.ChildNodes) Visit(child, style, isPre || element.LocalName == "pre", list);
            Finish();
        }

        private void Write(string text, Style style, bool isPre)
        {
            if (!isPre)
            {
                text = Blank().Replace(text, " ");
                // 一段开头的空白、接在空白后面的空白都不显示。
                if (_now.Pieces.Count == 0 || _now.Pieces[^1] is { Image: null, Text: var last } && last[^1] is ' ' or '\n') text = text.TrimStart(' ');
            }
            if (text.Length > 0) _now.Pieces.Add(new(text.ReplaceLineEndings("\n"), style));
        }

        private static Style Styled(string name, string css, Style style)
        {
            if (name is "b" or "strong" or "th" or ['h', >= '1' and <= '6']) style = style with { Bold = true };
            if (name is "i" or "em" or "cite" or "dfn" or "var" or "address") style = style with { Italic = true };
            if (Weight().Match(css) is { Success: true } weight) style = style with { Bold = weight.Groups[1].Value is "bold" or "bolder" || int.TryParse(weight.Groups[1].Value, out var number) && number >= 600 };
            if (Slant().Match(css) is { Success: true } slant) style = style with { Italic = slant.Groups[1].Value is "italic" or "oblique" };
            return style;
        }
    }

    // ---- 写：一段一段接成 Markdown ----

    private enum Kind { None, Text, List, Table }

    private sealed class Writer(Func<string, string?> image)
    {
        private static readonly object FakeBullets = new(), FakeNumbers = new();

        private readonly StringBuilder _text = new();
        private readonly List<(object List, int Indent)> _run = []; // 正在写的这一串列表项
        private Kind _last;
        private bool _isApart; // 中间隔着空段落或分割线

        /// <summary>里面有纯文字没有的东西。</summary>
        public bool IsRich { get; private set; }

        public string Write(IElement body)
        {
            foreach (var block in Reader.Read(body, false, default))
            {
                if (block.Table is { } table) WriteTable(table);
                else WriteParagraph(block);
            }
            return _text.ToString();
        }

        private void WriteParagraph(Block block)
        {
            var lines = Lines(block, block.IsHeading, false);
            if (lines.Count == 0) _isApart = _last != Kind.None;
            else if (block.Item is { } item) AddItem(item, string.Join(' ', lines));
            else if (FakeBullet().Match(lines[0]) is { Success: true } bullet) AddItem(new(FakeBullets, 1, "-"), string.Join(' ', [lines[0][bullet.Length..], .. lines[1..]]));
            else if (FakeNumber().Match(lines[0]) is { Success: true } number) AddItem(new(FakeNumbers, 1, number.Groups[1].Value + "."), string.Join(' ', [lines[0][number.Length..], .. lines[1..]]));
            else Add(Kind.Text, string.Join('\n', lines));
        }

        /// <summary>写成一行一行，每张图各占一行，空行去掉。</summary>
        private List<string> Lines(Block block, bool isBold, bool isPlain)
        {
            var lines = new List<string>();
            var runs = new List<Piece>();
            foreach (var piece in block.Pieces)
            {
                if (piece.Image is { } source)
                {
                    Flush();
                    if (image(source) is not { } address) continue;
                    lines.Add(ImageMarkdown(address));
                    IsRich = true;
                    continue;
                }
                var run = new Piece(piece.Text.Replace('\u00a0', ' '), isPlain ? default : piece.Style with { Bold = isBold || piece.Style.Bold });
                if (!run.Style.IsPlain && !string.IsNullOrWhiteSpace(run.Text)) IsRich = true;
                if (runs.Count > 0 && runs[^1].Style == run.Style) runs[^1] = runs[^1] with { Text = runs[^1].Text + run.Text };
                else runs.Add(run);
            }
            Flush();
            return lines;

            void Flush()
            {
                var text = string.Concat(runs.Select((run, i) => Emphasize(run, i > 0 ? runs[i - 1].Text : "", i + 1 < runs.Count ? runs[i + 1].Text : "")));
                lines.AddRange(text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
                runs.Clear();
            }
        }

        private void WriteTable(IHtmlTableElement table)
        {
            var grid = new List<Dictionary<int, IHtmlTableCellElement?>>(); // 合并的格子只在左上角写一次，别处是 null
            Dictionary<int, IHtmlTableCellElement?> Row(int i)
            {
                while (grid.Count <= i) grid.Add([]);
                return grid[i];
            }
            var rows = table.Rows.ToList();
            for (var i = 0; i < rows.Count; i++)
            {
                var column = 0;
                foreach (var cell in rows[i].Cells)
                {
                    while (Row(i).ContainsKey(column)) column++;
                    for (var y = i; y < Math.Min(rows.Count, i + Math.Max(1, cell.RowSpan)); y++)
                        for (var x = column; x < column + Math.Clamp(cell.ColumnSpan, 1, 100); x++) Row(y).TryAdd(x, y == i && x == column ? cell : null);
                }
            }
            var width = grid.Count == 0 ? 0 : grid.Max(row => row.Count == 0 ? 0 : row.Keys.Max() + 1);
            if (width == 0) return;
            IsRich = true;
            List<string> written = [], images = [];
            for (var i = 0; i < grid.Count; i++)
            {
                written.Add($"| {string.Join(" | ", Enumerable.Range(0, width).Select(x => Cell(grid[i].GetValueOrDefault(x), i == 0)))} |");
                if (i == 0) written.Add($"| {string.Join(" | ", Enumerable.Repeat("---", width))} |");
            }
            Add(Kind.Table, string.Join('\n', written));
            if (images.Count > 0) Add(Kind.Text, string.Join('\n', images));

            // 表头本来就加粗显示，不再写一遍；表格里的图只显示说明文字，挪到表格后面。
            string Cell(IHtmlTableCellElement? cell, bool isHeader)
            {
                if (cell is null) return "";
                var parts = new List<string>();
                foreach (var line in Reader.Read(cell, true, new(cell.LocalName == "th", false)).SelectMany(block => Lines(block, block.IsHeading, isHeader))) (line.StartsWith("![", StringComparison.Ordinal) ? images : parts).Add(line);
                return string.Join(' ', parts).Replace("|", "\\|");
            }
        }

        private void AddItem(ListItem item, string text)
        {
            IsRich = true;
            var continues = _last == Kind.List && !_isApart && (_run.Any(seen => seen.List == item.List) || item.Indent > _run[^1].Indent);
            if (!continues) _run.Clear();
            _run.Add((item.List, item.Indent));
            _text.Append(continues ? "\n" : Separator(Kind.List)).Append(' ', 4 * (item.Indent - 1)).Append(item.Marker).Append(' ').Append(text);
            (_last, _isApart) = (Kind.List, false);
        }

        private void Add(Kind kind, string text)
        {
            _text.Append(Separator(kind)).Append(text);
            _run.Clear();
            (_last, _isApart) = (kind, false);
        }

        /// <summary>相邻的文字只隔一个换行，列表和表格前后要空一行，不然紧跟在列表后的文字会被并进最后一项。</summary>
        private string Separator(Kind kind) => _last == Kind.None ? "" : _isApart || kind != Kind.Text || _last != Kind.Text ? "\n\n" : "\n";
    }

    /// <summary>
    /// 加上强调符号。CommonMark 只在符号外侧是空白或标点时才认“**注意：**明天”这种贴着标点的边界，中文里常常不是，
    /// 所以把边上的标点挪到符号外面，否则屏幕上露出星号。
    /// </summary>
    private static string Emphasize(Piece run, string before, string after)
    {
        var text = Special().Replace(run.Text, @"\$1");
        var core = text.Trim();
        if (core.Length == 0 || run.Style.IsPlain) return text;
        string leading = text[..text.IndexOf(core, StringComparison.Ordinal)], trailing = text[(leading.Length + core.Length)..];
        if (trailing.Length == 0 && Rune.DecodeFromUtf16(after, out var next, out _) == System.Buffers.OperationStatus.Done && !IsEdge(next))
            while (Rune.DecodeLastFromUtf16(core, out var last, out var length) == System.Buffers.OperationStatus.Done && IsPunctuation(last)) (core, trailing) = (core[..^length], last + trailing);
        if (leading.Length == 0 && Rune.DecodeLastFromUtf16(before, out var previous, out _) == System.Buffers.OperationStatus.Done && !IsEdge(previous))
            while (Rune.DecodeFromUtf16(core, out var first, out var length) == System.Buffers.OperationStatus.Done && IsPunctuation(first)) (core, leading) = (core[length..], leading + first);
        if (core.Length == 0) return text;
        var marker = (run.Style.Bold ? "**" : "") + (run.Style.Italic ? "*" : "");
        return leading + marker + core + marker + trailing;

        static bool IsEdge(Rune rune) => Rune.IsWhiteSpace(rune) || IsPunctuation(rune);
        static bool IsPunctuation(Rune rune) => Rune.IsPunctuation(rune) || Rune.IsSymbol(rune);
    }

    [GeneratedRegex(@"[\s()<>]")]
    private static partial Regex NeedsBrackets();

    [GeneratedRegex(@"([\\`*_\[\]])")]
    private static partial Regex Special();

    [GeneratedRegex(@"[ \t\r\n\f]+")]
    private static partial Regex Blank();

    // Word 的项目符号不是真列表：Symbol、Wingdings 字体里的一个字符加几个空格。
    [GeneratedRegex(@"^[·•●○◦▪■□◆◇Øø§➢►▶✓✔]\s+")]
    private static partial Regex FakeBullet();

    [GeneratedRegex(@"^([0-9]{1,3})[.)、．]\s+")]
    private static partial Regex FakeNumber();

    // 前面有别的字的是 Word 自己的 mso-bidi-font-weight，不算。
    [GeneratedRegex(@"(?<![\w-])font-weight\s*:\s*(\w+)", RegexOptions.IgnoreCase)]
    private static partial Regex Weight();

    [GeneratedRegex(@"(?<![\w-])font-style\s*:\s*(\w+)", RegexOptions.IgnoreCase)]
    private static partial Regex Slant();

    [GeneratedRegex(@"(?<![\w-])display\s*:\s*none", RegexOptions.IgnoreCase)]
    private static partial Regex IsHidden();
}
