using DJCat.Core.Projection;

namespace DJCat.Core.Tests;

public sealed class RichTextTests
{
    private static string? Address(string source) => source.StartsWith("https:", StringComparison.Ordinal) || source.StartsWith("file:///C:", StringComparison.Ordinal) ? source : null;

    [Fact]
    public void ReadsLikePro5()
    {
        var wrong = Golden.Load("paste")["documents"]!.AsArray().Select(d => (Html: (string)d!["html"]!, Expected: (string?)d["markdown"]))
            .Where(d => RichText.ToMarkdown(d.Html, Address) != d.Expected).Select(d => $"{d.Html}\n期望 {d.Expected}\n得到 {RichText.ToMarkdown(d.Html, Address)}").ToList();
        Assert.True(wrong.Count == 0, string.Join("\n\n", wrong));
    }

    /// <summary>比 Pro 5 读得好的几处。</summary>
    [Theory]
    [InlineData("<ol start=3><li>三</li><li>四</li></ol>", "3. 三\n4. 四")]
    [InlineData("<p><b>字</b><span style='display:none'>藏</span></p>", "**字**")]
    public void ReadsBetterThanPro5(string html, string expected) => Assert.Equal(expected, RichText.ToMarkdown(html, Address));
}
