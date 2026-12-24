using DJCat.Core.Markdown;

namespace DJCat.Core.Projection;

/// <summary>剪贴板里或拖进来的东西。</summary>
/// <param name="Files">资源管理器里复制的文件；不是文件时是 null。</param>
/// <param name="SaveBitmap">里面有图片本身时，把它存成 Pasted Image 并给出短名字。</param>
public sealed record Clip(string Text = "", string? Html = null, IReadOnlyList<string>? Files = null, Func<string>? SaveBitmap = null);

/// <summary>粘贴的结果：写进正文的字，和要告诉用户的话。</summary>
/// <param name="OnOwnLines">自成几行，不和光标两边的字挤在一行。</param>
/// <param name="Downloads">先写着网址、要下载下来换成短名字的图。</param>
public sealed record Pasted(string? Text = null, bool OnOwnLines = false, string? Hint = null, IReadOnlyList<string>? Downloads = null);

/// <summary>粘贴的规则，「粘贴」按钮、Ctrl+V 和拖入共用，与 Pro 5 相同。</summary>
public static class Paste
{
    public const string NeedsMarkdown = "图片要先勾上右上角的「使用 Markdown 语法」才能投送";
    public const string Nothing = "剪贴板里没有文字或图片";

    public static Pasted From(Clip clip, bool isMarkdown, PastedImages images)
    {
        var text = clip.Text.ReplaceLineEndings("\n");
        if (clip.Files is { } files)
        {
            var pictures = files.Select(ImageAddress.LocalPicture).OfType<string>().ToList();
            return pictures.Count == 0 ? new(Hint: Nothing) : isMarkdown ? Pictures(pictures, images) : new(Hint: NeedsMarkdown);
        }

        // 浏览器「复制图片」同时给出网址和图片本身：直接用图片，不必再下载。
        var isPicture = clip.SaveBitmap is not null && string.IsNullOrWhiteSpace(text);
        if (clip.Html is { } html && !isPicture)
        {
            if (isMarkdown)
            {
                var downloads = new List<string>();
                if (RichText.ToMarkdown(html, source => Address(source, images, downloads)) is { } markdown) return new(markdown, true, Downloads: downloads);
            }
            else if (html.Contains("<img", StringComparison.OrdinalIgnoreCase)) return new(string.IsNullOrWhiteSpace(text) ? null : text, Hint: NeedsMarkdown);
        }
        if (isPicture) return isMarkdown ? new(RichText.ImageMarkdown(clip.SaveBitmap!()), true) : new(Hint: NeedsMarkdown);
        return text.Length > 0 ? new(text) : new(Hint: Nothing);
    }

    /// <summary>每张图各占一行；网络共享上的不读（docs/adr/0015）。</summary>
    public static Pasted Pictures(IEnumerable<string> files, PastedImages images) =>
        new(string.Join('\n', files.Select(ImageAddress.LocalPicture).OfType<string>().Select(path => RichText.ImageMarkdown(images.Copy(path)))), true);

    /// <summary>网页图片先写网址；Word 和 QQ 的图是本机临时文件，存一份；写在 HTML 里的存下来。</summary>
    private static string? Address(string source, PastedImages images, List<string> downloads)
    {
        if (source.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return Embedded(source, images);
        if (source.StartsWith("http:", StringComparison.OrdinalIgnoreCase) || source.StartsWith("https:", StringComparison.OrdinalIgnoreCase))
        {
            if (!downloads.Contains(source)) downloads.Add(source);
            return source;
        }
        return ImageAddress.LocalPicture(source) is { } path ? images.Copy(path) : null;
    }

    private static string? Embedded(string source, PastedImages images)
    {
        var comma = source.IndexOf(',');
        if (comma < 0 || source[5..comma].ToLowerInvariant().Split(';') is not ([var type, ..] and [.., "base64"])) return null;
        var extension = type switch { "image/svg+xml" => ".svg", "image/x-icon" or "image/vnd.microsoft.icon" => ".ico", _ when type.StartsWith("image/", StringComparison.Ordinal) => "." + type[6..], _ => "" };
        if (!ImageAddress.Extensions.Contains(extension)) return null;
        try
        {
            var content = Convert.FromBase64String(Uri.UnescapeDataString(source[(comma + 1)..]));
            return images.Save(extension, temporary => File.WriteAllBytesAsync(temporary, content));
        }
        catch (FormatException) { return null; }
    }

    /// <summary>自成几行地插进去：光标不在行首就先换行，后面还有字就再换行。</summary>
    /// <param name="content">正文，换行只占一个字。</param>
    /// <returns>真正插入的字，和插完以后光标离开头多远：停在图文末尾，不到下一行去。</returns>
    public static (string Text, int Caret) OnOwnLines(string content, int start, int length, string text)
    {
        var prefix = start == 0 || content[start - 1] is '\n' or '\r' ? "" : "\n";
        var suffix = start + length == content.Length || content[start + length] is '\n' or '\r' ? "" : "\n";
        return (prefix + text + suffix, prefix.Length + text.Length);
    }

    /// <summary>下载好的图：把正文里这个网址的图都换成短名字（大小写不同的是另一张），光标留在原来那个字旁边。</summary>
    public static (string Text, int Caret) Swap(string content, int caret, string url, string name)
    {
        string old = RichText.ImageMarkdown(url), swapped = RichText.ImageMarkdown(name);
        var moved = caret;
        for (var at = content.IndexOf(old, StringComparison.Ordinal); at >= 0; at = content.IndexOf(old, at + old.Length, StringComparison.Ordinal))
            if (caret >= at + old.Length) moved += swapped.Length - old.Length;
            else if (caret > at) moved -= caret - at;
        return (content.Replace(old, swapped, StringComparison.Ordinal), moved);
    }

    /// <summary>拖到这一点上松手，该插在第几个字前面。</summary>
    /// <param name="edges">第几个字占的上下边和左右边。</param>
    public static int IndexAt(string content, double x, double y, Func<int, (double Top, double Bottom, double Left, double Right)> edges)
    {
        int low = 0, high = content.Length;
        while (low < high)
        {
            var middle = (low + high) / 2;
            var (top, bottom, left, right) = edges(middle);
            // 换行符不管点在它右边多远，都插在它前面，不然会跑到下一行去。
            if (bottom <= y || top <= y && content[middle] is not ('\r' or '\n') && (left + right) / 2 <= x) low = middle + 1;
            else high = middle;
        }
        return low;
    }
}
