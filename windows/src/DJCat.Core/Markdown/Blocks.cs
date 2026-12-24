namespace DJCat.Core.Markdown;

[Flags]
public enum TextStyles { None = 0, Bold = 1, Italic = 2, Strike = 4, Code = 8 }

/// <summary>一段样子相同的字，换行写成 <c>\n</c>。</summary>
public readonly record struct TextRun(string Text, TextStyles Styles = TextStyles.None, string? Link = null);

/// <summary>Markdown 正文从上到下的一块。</summary>
public abstract record Block;

/// <param name="Heading">几级标题；0 是普通段落。</param>
public sealed record ProseBlock(TextRun[] Runs, int Heading = 0) : Block;

/// <param name="Source">正文里写的地址，读哪里由 <see cref="ImageAddress"/> 决定。</param>
public sealed record PictureBlock(string Source, string Alt) : Block;

public sealed record CodeBlock(string Text, string Language) : Block;

/// <param name="Alert">note、tip、important、warning 或 caution；普通引用是 null。</param>
public sealed record QuoteBlock(string? Alert, Block[] Blocks) : Block;

public sealed record ListBlock(ListItem[] Items) : Block;

/// <param name="Number">有序列表的编号。</param>
/// <param name="Checked">任务列表打没打勾。</param>
public sealed record ListItem(Block[] Blocks, int? Number = null, bool? Checked = null);

/// <param name="Rows">第一行是表头，每行的格数相同。</param>
public sealed record TableBlock(TextRun[][][] Rows, ColumnAlign[] Aligns) : Block;

public enum ColumnAlign { Left, Center, Right }

public sealed record RuleBlock : Block;
