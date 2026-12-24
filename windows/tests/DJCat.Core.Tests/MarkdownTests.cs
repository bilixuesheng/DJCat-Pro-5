using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using DJCat.Core.Markdown;

namespace DJCat.Core.Tests;

public class MarkdownTests
{
    private static readonly JsonSerializerOptions Readable = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static TheoryData<string, string> Documents()
    {
        var data = new TheoryData<string, string>();
        foreach (var d in Golden.Load("markdown")["documents"]!.AsArray()) data.Add(d!["markdown"]!.GetValue<string>(), d["blocks"]!.ToJsonString(Readable));
        return data;
    }

    [Theory, MemberData(nameof(Documents))]
    public void ReadsLikePro5(string markdown, string expected) => Assert.Equal(expected, Describe(MarkdownReader.Read(markdown)).ToJsonString(Readable));

    // 这几处有意比 Pro 5 好：段首的全角空格留着，网址遇到中文标点就结束、不吞掉后面的加粗，表格下面紧挨着的字不算进表格。
    [Theory]
    [InlineData("　　全角空格开头\n　　第二行", """[{"text":[{"t":"\u3000\u3000全角空格开头\n\u3000\u3000第二行"}]}]""")]
    [InlineData("https://example.com/课件。", """[{"text":[{"t":"https://example.com/课件","a":"https://example.com/课件"},{"t":"。"}]}]""")]
    [InlineData("https://example.com/a**b**", """[{"text":[{"t":"https://example.com/a","a":"https://example.com/a"},{"t":"b","s":"b"}]}]""")]
    [InlineData("| A |\n|---|\n| 1 |\n后面的字\n- 列表", """[{"table":[[[{"t":"A"}]],[[{"t":"1"}]]],"aligns":["left"]},{"text":[{"t":"后面的字"}]},{"list":[{"mark":"•","blocks":[{"text":[{"t":"列表"}]}]}]}]""")]
    public void ReadsBetterThanPro5(string markdown, string expected) => ReadsLikePro5(markdown, expected);

    [Fact]
    public void ReadsTheSamePicturesAsPro5()
    {
        foreach (var s in Golden.Load("markdown")["sources"]!.AsArray())
        {
            var (source, kind, value) = ((string)s!["source"]!, (string)s["kind"]!, (string)s["value"]!);
            var address = ImageAddress.Parse(source, "ROOT");
            // Pro 5 的 :/ 是 Qt 资源，Pro 6 没有。
            Assert.Equal((source, kind == "resource" ? "unsupported" : kind, value), (source, address.Place.ToString().ToLowerInvariant(), address.Value.Replace(@"ROOT\", "ROOT/")));
        }
    }

    [Fact]
    public void ColorsCodeWithoutChangingIt()
    {
        const string code = "def f(x):\n    # 注释\n    return \"字\" + x";
        var pieces = CodeHighlight.Read(code, "python", dark: true);
        Assert.Equal(code, string.Concat(pieces.Select(p => p.Text)));
        Assert.NotNull(pieces.First(p => p.Text == "def").Color);
        Assert.NotEqual(pieces.First(p => p.Text == "def").Color, pieces.First(p => p.Text.Contains("注释")).Color);
        Assert.Equal([(code, null)], CodeHighlight.Read(code, "没有这种语言", dark: false));
        foreach (var language in new[] { "c", "cpp", "java", "js", "html", "css", "sql", "ps1", "cs", "xml" }) Assert.Equal(code, string.Concat(CodeHighlight.Read(code, language, dark: false).Select(p => p.Text)));
    }

    [Theory]
    [InlineData("<svg xmlns='http://www.w3.org/2000/svg' width='40' height='20px'/>", 40, 20)]
    [InlineData("\uFEFF<?xml version='1.0'?><!DOCTYPE svg PUBLIC '-//W3C//DTD SVG 1.1//EN' 'http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd'><svg viewBox='0 0 24 12'/>", 24, 12)]
    [InlineData("<svg width='100%' height='30' viewBox='0,0,20,10'/>", 60, 30)]
    [InlineData("<svg/>", 300, 150)]
    [InlineData("<html/>", null, null)]
    [InlineData("<svg", null, null)]
    [InlineData("GIF89a", null, null)]
    public void ReadsTheSizeOfAnSvg(string text, int? width, int? height) =>
        Assert.Equal(width is { } w && height is { } h ? (w, h) : null, SvgSize.Read(System.Text.Encoding.UTF8.GetBytes(text)));

    [Theory]
    [InlineData("<svg xmlns='http://www.w3.org/2000/svg' width='40px' height='20' preserveAspectRatio='none'><rect/></svg>", "0 0 40 20")]
    [InlineData("<svg xmlns='http://www.w3.org/2000/svg' viewBox='2 2 8 8' width='100%'><rect/></svg>", "2 2 8 8")]
    [InlineData("<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 8 8'><rect></svg>", null)] // 后面写坏了
    [InlineData("<html/>", null)]
    public void SvgFitsASquare(string text, string? box)
    {
        var fitted = SvgSize.Fit(System.Text.Encoding.UTF8.GetBytes(text), 64) is { } svg ? System.Xml.Linq.XElement.Load(new MemoryStream(svg)) : null;
        Assert.Equal(box is null ? null : (box, "64", "64", null), fitted is null ? ((string?, string?, string?, string?)?)null : ((string?)fitted.Attribute("viewBox"), (string?)fitted.Attribute("width"), (string?)fitted.Attribute("height"), (string?)fitted.Attribute("preserveAspectRatio")));
    }

    [Fact]
    public void WideTablesShrinkTheirWideColumns()
    {
        Assert.Equal([150, 250], TableColumns.Fit([100, 200], 400));
        Assert.Equal([50, 175, 175], TableColumns.Fit([50, 900, 300], 400));
        Assert.Equal([100, 100], TableColumns.Fit([300, 300], 200));
    }

    [Theory]
    [InlineData("8.8.8.8", true), InlineData("100.64.0.1", false), InlineData("172.31.0.1", false), InlineData("172.32.0.1", true), InlineData("169.254.169.254", false), InlineData("224.0.0.1", false), InlineData("0.0.0.0", false)]
    [InlineData("::1", false), InlineData("fe80::1", false), InlineData("fd00::1", false), InlineData("::ffff:10.0.0.1", false), InlineData("2408:8000::1", true), InlineData("2002:a00:1::", false), InlineData("64:ff9b::a00:1", false), InlineData("ff02::1", false)]
    public void OnlyPublicAddresses(string address, bool isPublic) => Assert.Equal(isPublic, ImageAddress.IsPublic(System.Net.IPAddress.Parse(address)));

    [Theory]
    [InlineData("http://127.0.0.1:9/a.png"), InlineData("http://localhost:9/a.png")]
    public Task NeverConnectsToThisComputer(string url) => Assert.ThrowsAsync<HttpRequestException>(() => ImageDownload.Fetch(url, default));

    private static JsonArray Describe(IEnumerable<Block> blocks) => new(blocks.Select(Describe).ToArray());

    private static JsonNode Describe(Block block) => block switch
    {
        ProseBlock { Heading: 0 } text => new JsonObject { ["text"] = Describe(text.Runs) },
        ProseBlock text => new JsonObject { ["text"] = Describe(text.Runs), ["heading"] = text.Heading },
        PictureBlock picture => new JsonObject { ["image"] = picture.Source, ["alt"] = picture.Alt },
        CodeBlock code => new JsonObject { ["code"] = code.Text, ["language"] = code.Language },
        QuoteBlock quote => new JsonObject { ["quote"] = quote.Alert ?? "quote", ["blocks"] = Describe(quote.Blocks) },
        ListBlock list => new JsonObject
        {
            ["list"] = new JsonArray(list.Items.Select(i => (JsonNode)new JsonObject
            {
                ["mark"] = i.Checked is { } on ? on : i.Number is { } n ? n + "." : "•", ["blocks"] = Describe(i.Blocks),
            }).ToArray()),
        },
        TableBlock table => new JsonObject
        {
            ["table"] = new JsonArray(table.Rows.Select(r => (JsonNode)new JsonArray(r.Select(c => (JsonNode)Describe(c)).ToArray())).ToArray()),
            ["aligns"] = new JsonArray(table.Aligns.Select(a => (JsonNode)a.ToString().ToLowerInvariant()).ToArray()),
        },
        _ => new JsonObject { ["rule"] = true },
    };

    private static JsonArray Describe(TextRun[] runs) => new(runs.Select(r =>
    {
        var run = new JsonObject { ["t"] = r.Text };
        var styles = string.Concat(new[] { (TextStyles.Bold, "b"), (TextStyles.Code, "c"), (TextStyles.Italic, "i"), (TextStyles.Strike, "s") }.Where(s => r.Styles.HasFlag(s.Item1)).Select(s => s.Item2));
        if (styles.Length > 0) run["s"] = styles;
        if (r.Link is not null) run["a"] = r.Link;
        return (JsonNode)run;
    }).ToArray());
}
