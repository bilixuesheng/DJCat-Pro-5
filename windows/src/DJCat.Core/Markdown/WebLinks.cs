using System.Text.RegularExpressions;

namespace DJCat.Core.Markdown;

/// <summary>找出直接写在正文里的网址，规则照 Pro 5 用的 linkify-it：带不带 http 都认，中文标点结束网址，结尾的标点不算进去。</summary>
internal static partial class WebLinks
{
    [GeneratedRegex(@"(?<![\w@./\-])(?:(?<scheme>https?://|ftp://|mailto:)|(?<name>[\w][\w.+\-]*@)?(?=(?:[a-z0-9](?:[a-z0-9\-]*[a-z0-9])?\.)+(?:[a-z]{2}|com|net|org|edu|gov|biz|info|pro|web|xxx|aero|asia|coop|museum|shop|name)(?![\w\-])))(?:[^\s\p{P}\p{S}]|[-_.~:/?#\[\]@!$&'()*+,;=%])+", RegexOptions.IgnoreCase)]
    private static partial Regex Candidate();

    public static IEnumerable<(int Start, int Length, string Url)> Find(string text)
    {
        if (!text.Contains('.') && !text.Contains(':')) yield break;
        foreach (Match m in Candidate().Matches(text))
        {
            var length = TrimEnd(m.ValueSpan);
            var written = m.Value[..length];
            var scheme = m.Groups["scheme"];
            if (scheme.Success && length <= scheme.Length) continue;
            yield return (m.Index, length, scheme.Success ? written : m.Groups["name"].Success ? "mailto:" + written : "http://" + written);
        }
    }

    /// <summary>句末的标点和没配对的右括号不属于网址。</summary>
    private static int TrimEnd(ReadOnlySpan<char> link)
    {
        var length = link.Length;
        while (length > 0)
        {
            var last = link[length - 1];
            if (last == ')' && link[..length].Count('(') >= link[..length].Count(')')) break;
            if (!".,;:!?'\"*)]".Contains(last)) break;
            length--;
        }
        return length;
    }
}
