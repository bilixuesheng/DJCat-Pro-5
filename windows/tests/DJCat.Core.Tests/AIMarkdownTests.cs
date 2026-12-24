using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using DJCat.Core.AI;
using DJCat.Core.Settings;

namespace DJCat.Core.Tests;

public sealed class AIMarkdownTests : IDisposable
{
    private const string Root = "https://api.test";

    private readonly TemporaryFolder _temporary = new();
    private readonly SettingsFile _file;
    private readonly AIMarkdownSettings _settings;
    private readonly List<(string Address, JsonObject Body)> _sent = [];
    private Func<HttpRequestMessage, HttpResponseMessage> _answer = _ => throw new HttpRequestException("没有网");
    private Func<string, byte[]?> _picture = _ => null;

    public AIMarkdownTests()
    {
        _file = new(_temporary.File("UserConfig.json"));
        _settings = new AppSettings(_file, true).AIMarkdown;
    }

    public void Dispose()
    {
        _file.Dispose();
        _temporary.Dispose();
    }

    private AIMarkdown Client() => new(new HttpClient(new FakeServer(request =>
    {
        var body = request.Content is null ? [] : JsonNode.Parse(request.Content.ReadAsStringAsync().Result)!.AsObject();
        lock (_sent) _sent.Add((request.RequestUri!.PathAndQuery, body));
        return _answer(request);
    })), Root, () => "abc", _settings, (source, _) => Task.FromResult(_picture(source)));

    private static HttpResponseMessage Json(string text, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };

    private static string Piece(string text, string? reason = null) => "data: " + new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["delta"] = new JsonObject { ["content"] = text }, ["finish_reason"] = reason }) }.ToJsonString() + "\n\n";

    private static HttpResponseMessage Stream(params string[] lines) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(string.Concat(lines), Encoding.UTF8, "text/event-stream"),
        Headers = { { "X-RateLimit-Remaining", "7" }, { "X-RateLimit-Cost", "2" } },
    };

    private Task<Conversion> Convert(string text, List<string>? received = null) => Client().Convert(text, piece => received?.Add(piece), default);

    public static TheoryData<string> Texts() => [.. Golden.Load("ai")["texts"]!.AsArray().Select(t => (string)t!["text"]!)];

    [Theory]
    [MemberData(nameof(Texts))]
    public void MarkersMatchPro5(string text)
    {
        var answer = Golden.Load("ai")["texts"]!.AsArray().Single(t => (string)t!["text"]! == text)!;
        var markers = new ImageMarkers(text);
        Assert.Equal((string)answer["protected"]!, markers.Text);
        Assert.Equal(answer["images"]!.AsArray().Select(i => ((string)i!["marker"]!, (string)i["source"]!)), markers.Pictures);
        foreach (var reply in answer["replies"]!.AsArray()) Assert.Equal((string)reply!["text"]!, markers.Restore((string)reply["reply"]!));
    }

    [Fact]
    public async Task StreamsTheAnswerAndPutsThePicturesBack()
    {
        _answer = _ => Stream(": 心跳\n\n", Piece("**语文**\n"), "data: {\"choices\":[]}\n\n", Piece("【图1】"), Piece("", "stop"), "data: [DONE]\n\n");
        _picture = source => source == "a.png" ? [1, 2, 3] : null;
        var received = new List<string>();

        var conversion = await Convert("语文\n![](a.png)\n![](没有.png)", received);

        Assert.Equal(new Conversion("**语文**\n![](a.png)", null, 7, 2), conversion);
        Assert.Equal(["**语文**\n", "【图1】"], received);
        var (address, body) = Assert.Single(_sent);
        Assert.Equal("/ai/markdown", address);
        Assert.Equal("""{"content":"语文\n【图1】\n【图2】","machine_id":"abc","images":[{"marker":"【图1】","data":"AQID"}]}""", body.ToJsonString(new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }

    [Theory]
    [InlineData(false, "加粗", null)]
    [InlineData(true, "  ", null)]
    [InlineData(true, " 加粗\n", "加粗")]
    public async Task SendsTheCustomStyleOnlyWhenItIsOn(bool enabled, string style, string? sent)
    {
        (_settings.CustomStyleEnabled.Value, _settings.CustomStyle.Value) = (enabled, style);
        _answer = _ => Stream(Piece("好", "stop"), "data: [DONE]\n\n");
        Assert.Equal("好", (await Convert("好")).Text);
        Assert.Equal(sent, (string?)_sent[0].Body["custom_style"]);
    }

    [Fact]
    public async Task ShowsWhatTheServerSaid()
    {
        _answer = _ =>
        {
            var response = Json("""{"error":"x","message":"今天的额度用完了"}""", HttpStatusCode.TooManyRequests);
            response.Headers.Add("X-RateLimit-Remaining", "0");
            return response;
        };
        Assert.Equal(new Conversion(null, "今天的额度用完了", 0, 1), await Convert("一"));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadGateway, "电教猫 Pro 基础服务器已离线，请等待修复。")]
    [InlineData(HttpStatusCode.GatewayTimeout, "电教猫 Pro 基础服务器已离线，请等待修复。")]
    [InlineData(HttpStatusCode.InternalServerError, "AI 服务暂时不可用（500）")]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, "AI 服务暂时不可用（413）")]
    public async Task BlamesTheRightSide(HttpStatusCode status, string problem)
    {
        _answer = _ => new(status) { Content = new StringContent("<html>nginx</html>") };
        Assert.Equal(new Conversion(null, problem, null, 1), await Convert("一"));
    }

    [Fact]
    public async Task SaysCheckTheNetworkWhenNothingAnswers() =>
        Assert.Equal("无法连接电教猫 Pro 服务器。请先检查这台电脑的网络；网络正常时，可能是服务器暂时离线。", (await Convert("一")).Problem);

    public static TheoryData<string[], string> Broken() => new()
    {
        { [Piece("一半")], "AI 服务流式响应未正常结束，请重试。" },
        { [Piece("一半"), "data: [DONE]\n\n"], "AI 服务流式响应未正常结束，请重试。" },
        { [Piece("一半", "length"), "data: [DONE]\n\n"], "AI 输出过长，请缩短输入后重试。" },
        { [Piece("一半", "content_filter")], "AI 整理未正常完成，请重试。" },
        { ["data: 不是 JSON\n\n"], "AI 服务返回的内容读不懂，请重试。" },
        { ["data: {\"choices\":[{\"delta\":3}]}\n\n"], "AI 服务返回的内容读不懂，请重试。" },
        { [Piece("  \n", "stop"), "data: [DONE]\n\n"], "AI 没有返回内容，请重试。" },
    };

    [Theory]
    [MemberData(nameof(Broken))]
    public async Task ABrokenStreamIsNotAResult(string[] lines, string problem)
    {
        _answer = _ => Stream(lines);
        Assert.Equal(new Conversion(null, problem, 7, 2), await Convert("一"));
    }

    [Fact]
    public async Task StopsWhenCancelled()
    {
        using var cancel = new CancellationTokenSource();
        _answer = _ => Stream(Piece("一"), Piece("二", "stop"), "data: [DONE]\n\n");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Client().Convert("一", _ => cancel.Cancel(), cancel.Token));
    }

    [Theory]
    [InlineData("""{"remaining":3,"limit":15,"cost":2,"peak_enabled":true,"machine_code":"DJ-000123"}""", 3, 15, 2, true, "DJ-000123")]
    [InlineData("""{"remaining":0,"limit":0,"peak_enabled":false,"machine_code":"坏的"}""", 0, 0, 1, false, "")]
    [InlineData("""{"remaining":1,"limit":15}""", 1, 15, 1, true, "")]
    public async Task AsksForTheQuota(string json, int remaining, int limit, int cost, bool hasPeak, string code)
    {
        _answer = _ => Json(json);
        Assert.Equal(new Quota(remaining, limit, cost, hasPeak), await Client().AskQuota());
        Assert.Equal("/ai/markdown/quota?machine_id=abc", _sent[0].Address);
        Assert.Equal(code, _settings.MachineCode.Value);
    }

    [Theory]
    [InlineData("""{"limit":15}""", HttpStatusCode.OK)]
    [InlineData("不是 JSON", HttpStatusCode.OK)]
    [InlineData("""{"remaining":1,"limit":15}""", HttpStatusCode.InternalServerError)]
    public async Task NoQuotaWhenTheAnswerIsNoGood(string json, HttpStatusCode status)
    {
        _answer = _ => Json(json, status);
        Assert.Null(await Client().AskQuota());
    }

    [Fact]
    public async Task ReportsUntilItGetsThrough()
    {
        var time = new FakeTime(new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        var registering = Client().Register(time, default);
        foreach (var (wait, tries) in new[] { (30, 1), (60, 2), (120, 3), (300, 4), (600, 5) })
        {
            await Until(() => _sent.Count == tries && time.Waiting == 1);
            time.Pass(TimeSpan.FromSeconds(wait - 1));
            await Task.Delay(20);
            Assert.Equal(tries, _sent.Count);
            time.Pass(TimeSpan.FromSeconds(1));
        }
        await Until(() => _sent.Count == 6 && time.Waiting == 1);
        _answer = _ => Json("""{"machine_code":"DJ-123456"}""");
        time.Pass(TimeSpan.FromSeconds(600));
        await registering.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("DJ-123456", _settings.MachineCode.Value);
        Assert.Equal(("/ai/markdown/register", "abc"), (_sent[^1].Address, (string?)_sent[^1].Body["machine_id"]));

        static async Task Until(Func<bool> met)
        {
            for (var i = 0; i < 500 && !met(); i++) await Task.Delay(10);
            Assert.True(met());
        }
    }
}
