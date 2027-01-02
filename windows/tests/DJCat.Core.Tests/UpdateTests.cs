using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using DJCat.Core.AppStore;
using DJCat.Core.Update;

namespace DJCat.Core.Tests;

public sealed class UpdateTests : IDisposable
{
    private const string Root = "https://api.test", PreviewPackage = "https://store.test/pre.zip";
    private readonly TemporaryFolder _temporary = new();
    private readonly FakeHost _host = new();
    private readonly FakeMessages _messages = new();
    private readonly FakeTime _time = new(new(2026, 12, 24, 2, 32, 0, TimeSpan.Zero));
    private readonly byte[] _package = Package("djcat.exe", "updater.exe", "Assets/a.txt");
    private HttpResponseMessage? _official, _preview;
    private Func<HttpRequestMessage, HttpResponseMessage>? _serve;

    public UpdateTests()
    {
        SynchronizationContext.SetSynchronizationContext(new OneAtATime());
        Directory.CreateDirectory(App);
        File.WriteAllText(Path.Combine(App, "updater.exe"), "");
    }

    private string App => _temporary.File("DJCat Pro");

    public void Dispose()
    {
        SynchronizationContext.SetSynchronizationContext(null);
        _temporary.Dispose();
    }

    private HttpClient Http => new(new FakeServer(request => request.RequestUri!.AbsoluteUri switch
    {
        Root + "/" => _official ?? new(HttpStatusCode.BadGateway),
        Root + "/app-store/client-preview" => _preview ?? new(HttpStatusCode.NotFound),
        _ => _serve?.Invoke(request) ?? FakeServer.Serve(request, _package),
    }));

    private static readonly Mirrors NoMirrors = new(new(), "", []);

    private UpdateApi Api(string current) => new(Http, NoMirrors, Root, current) { RetryWait = TimeSpan.Zero };

    private UpdateSession Session(string current = "6.0.0-pre.1", string? disguise = null) => new(Api(current), NoMirrors, Http, new(App), _host, _messages, _time, () => disguise);

    private static HttpResponseMessage Json(JsonObject answer) => new(HttpStatusCode.OK) { Content = new StringContent(answer.ToJsonString()) };
    private static HttpResponseMessage Official(string version, string note = "") => Json(new() { ["latest_version"] = version, ["update_note"] = note });
    private HttpResponseMessage Preview(string version, string? sha = null) => Json(new() { ["latest_version"] = version, ["update_note"] = "- 新的", ["url"] = PreviewPackage, ["sha256"] = sha ?? Convert.ToHexStringLower(SHA256.HashData(_package)) });

    private static byte[] Package(params string[] names)
    {
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var name in names)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write(name);
            }
        return zip.ToArray();
    }

    [Theory]
    [InlineData("6.0.0-pre.1", "5.2.9", "6.0.0-pre.2", "6.0.0-pre.2")] // 转正以前
    [InlineData("6.0.0-pre.1", "6.0.0", "6.0.0-pre.2", "6.0.0")] // 转正那天自己回到正式版
    [InlineData("6.0.0-pre.2", "5.2.9", "6.0.0-pre.2", null)]
    [InlineData("6.0.0-pre.1", null, "6.0.0-pre.2", "6.0.0-pre.2")]
    [InlineData("6.0.0-pre.1", "5.2.9", null, null)]
    [InlineData("6.0.0", "6.0.0", "6.0.1-pre.1", null)] // 正式版的用户收不到预览版
    [InlineData("6.0.0", "6.0.1", null, "6.0.1")]
    public async Task TheNewestOfBothChannelsIsOffered(string current, string? official, string? preview, string? offered)
    {
        (_official, _preview) = (official is null ? null : Official(official), preview is null ? null : Preview(preview));

        Assert.Equal(offered, (await Api(current).Newer(default))?.Version);
    }

    [Fact]
    public async Task PreviewWithoutATrustworthyPackageIsIgnored()
    {
        (_official, _preview) = (Official("5.2.9"), Preview("6.0.0-pre.2", "不是校验值"));

        Assert.Null(await Api("6.0.0-pre.1").Newer(default));
    }

    [Fact]
    public async Task EscapedNotesOfTheOfficialChannelAreReadable()
    {
        _official = Official("6.0.1", @"### \u66f4\u65b0\n- 一\n- 二");

        Assert.Equal("### 更新\n- 一\n- 二", (await Api("6.0.0").Newer(default))!.Notes);
    }

    [Fact]
    public async Task NotesAreWhatChangedWithoutTheDownloadTable()
    {
        _official = Official("6.0.1", @"## [6.0.1] - 2027-01-02 - 体验更新\n\n### 问题修复\n\n- 一\n\n---\n\n### 下载\n\n| 平台 |");

        Assert.Equal("### 问题修复\n\n- 一", (await Api("6.0.0").Newer(default))!.Notes);
    }

    [Fact]
    public async Task UpdateIsDownloadedUnpackedAndHandedToTheUpdater()
    {
        (_official, _preview) = (Official("5.2.9"), Preview("6.0.0-pre.2"));
        var session = Session();
        var steps = new List<UpdateStep>();
        session.Changed += () => { if (steps.LastOrDefault() != session.Step) steps.Add(session.Step); };

        await session.Check();
        Assert.Equal((UpdateStep.Available, "6.0.0-pre.2", new DateTime(2026, 12, 24, 10, 32, 0)), (session.Step, session.Release!.Version, session.CheckedAt!.Value.DateTime));
        await session.Download();

        Assert.Equal([UpdateStep.Checking, UpdateStep.Available, UpdateStep.Downloading, UpdateStep.Unpacking, UpdateStep.Ready], steps);
        var staged = Assert.Single(Directory.GetFileSystemEntries(Path.Combine(App, "Updata"))); // 压缩包不留
        Assert.Equal("Assets/a.txt", File.ReadAllText(Path.Combine(staged, "Assets", "a.txt")));

        var handed = 0;
        session.Handed += () => handed++;
        await session.Install();
        Assert.Equal(["close DJCat Pro", $"start updater.exe {Environment.ProcessId} {App} {Environment.ProcessPath} {staged}"], _host.Calls);
        Assert.Equal((UpdateStep.Installing, 1), (session.Step, handed));
        Assert.Empty(_messages.Asked);
    }

    [Fact]
    public async Task TheDisguiseIsPutOnTheNewVersionToo()
    {
        _official = Official("6.0.1");
        var session = Session("6.0.0", disguise: "SmartClass 4");
        await session.Check();
        await session.Download();

        await session.Install();

        Assert.EndsWith($" {Directory.GetDirectories(Path.Combine(App, "Updata")).Single()} SmartClass 4", _host.Calls.Last());
    }

    [Fact]
    public async Task ProgramsInTheFolderAreClosedOnlyAfterAsking()
    {
        (_official, _preview) = (Official("5.2.9"), Preview("6.0.0-pre.2"));
        var session = Session();
        await session.Check();
        await session.Download();
        _host.Running.Add(App);
        _messages.Answer = false;

        await session.Install();
        Assert.Contains("· app.exe", _messages.Asked.Single());
        Assert.Empty(_host.Calls);
        Assert.Equal(UpdateStep.Ready, session.Step);

        _messages.Answer = true;
        await session.Install();
        Assert.Equal(UpdateStep.Installing, session.Step);
    }

    [Theory]
    [InlineData("djcat.exe")] // 没有更新器：换上去以后就再也更新不了了
    [InlineData("updater.exe")]
    public async Task IncompletePackageIsNotOfferedForInstalling(string only)
    {
        _official = Official("6.0.1");
        _serve = request => FakeServer.Serve(request, Package(only, "Assets/a.txt"));
        var session = Session("6.0.0");
        await session.Check();

        await session.Download();

        Assert.Equal(UpdateStep.Available, session.Step);
        Assert.StartsWith("更新包里没有", session.Problem);
    }

    [Fact]
    public async Task AlteredPackageIsRefusedAndCanBeRetried()
    {
        (_official, _preview) = (Official("5.2.9"), Preview("6.0.0-pre.2", new string('0', 64)));
        var session = Session();
        await session.Check();

        await session.Download();

        Assert.Equal((UpdateStep.Available, "下载文件 SHA-256 校验失败"), (session.Step, session.Problem));
        Assert.True(session.TakeNews());
    }

    [Fact]
    public async Task CancelGoesBackWithoutAProblem()
    {
        _official = Official("6.0.1");
        var session = Session("6.0.0");
        await session.Check();
        Assert.True(session.TakeNews());
        Assert.False(session.TakeNews()); // 只说一次
        _serve = request =>
        {
            session.Cancel();
            return FakeServer.Serve(request, _package);
        };

        await session.Download();

        Assert.Equal((UpdateStep.Available, ""), (session.Step, session.Problem));
        Assert.False(session.TakeNews()); // 是人自己取消的
    }

    [Fact]
    public async Task CheckAtStartWaitsForTheNetwork()
    {
        var session = Session("6.0.0");
        var checking = session.Start(check: true);
        await Until(() => _time.Waiting == 1);
        Assert.Equal((UpdateStep.Idle, "服务器返回 HTTP 502"), (session.Step, session.Problem));

        _official = Official("6.0.1");
        _time.Pass(TimeSpan.FromSeconds(30));
        await checking;

        Assert.Equal((UpdateStep.Available, ""), (session.Step, session.Problem));
    }

    [Fact]
    public void FailureOfTheUpdaterIsToldOnce()
    {
        var folder = new UpdateFolder(App);
        File.WriteAllText(Path.Combine(App, "update-failed.txt"), "安装目录正被其他程序占用\nC:\\log\n", new System.Text.UTF8Encoding(true));

        Assert.Equal("安装目录正被其他程序占用", folder.TakeFailure());
        Assert.Null(folder.TakeFailure());
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }
}
