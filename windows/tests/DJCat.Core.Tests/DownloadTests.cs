using System.Net;
using System.Security.Cryptography;
using DJCat.Core.Network;

namespace DJCat.Core.Tests;

public sealed class DownloadTests : IDisposable
{
    private const string Address = "https://example.test/app.zip";
    private static readonly byte[] Content = RandomNumberGenerator.GetBytes(3_000_000);
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private string Target => _folder.File("downloads/app.zip");
    private string[] Files => Directory.Exists(Path.GetDirectoryName(Target)) ? [.. Directory.GetFiles(Path.GetDirectoryName(Target)!).Select(f => Path.GetFileName(f)!)] : [];

    private Download Start(FakeServer server, Action<string>? check = null, long limit = long.MaxValue, string? sha256 = null, SemaphoreSlim? slots = null) =>
        new(new HttpClient(server), Address, Target, check ?? (_ => { }), limit, sha256) { RetryWait = TimeSpan.Zero, Slots = slots ?? new(64) };

    [Fact]
    public async Task AServerThatSupportsRangesIsReadInPieces()
    {
        var ranges = new HashSet<long>();
        var server = new FakeServer(r =>
        {
            if (r.Headers.Range is { } range) lock (ranges) ranges.Add(range.Ranges.Single().From!.Value);
            return FakeServer.Serve(r, Content);
        });
        var last = default(DownloadProgress);
        var download = Start(server, sha256: Convert.ToHexStringLower(SHA256.HashData(Content)));
        download.Progress += p => last = p;
        await download.Run(default);
        Assert.Equal(Content, File.ReadAllBytes(Target));
        Assert.True(ranges.Count >= Download.Connections);
        Assert.Equal((Content.Length, Content.Length), ((int)last.Received, (int)last.Total));
        Assert.Equal(["app.zip"], Files);
    }

    [Fact]
    public async Task AServerThatIgnoresRangesIsReadInOneGo()
    {
        await Start(new(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Content) })).Run(default);
        Assert.Equal(Content, File.ReadAllBytes(Target));
    }

    [Fact]
    public async Task ARangeThatIsNotHonoredFallsBackToOneGo()
    {
        // 探路时像是会分段，真要一段时却给了整个文件。
        await Start(new(r => r.Headers.Range?.Ranges.Single() is { From: 1, To: 1 } ? FakeServer.Serve(r, Content) : new(HttpStatusCode.OK) { Content = new ByteArrayContent(Content) })).Run(default);
        Assert.Equal(Content, File.ReadAllBytes(Target));
    }

    [Theory, InlineData(0), InlineData(1), InlineData(5)]
    public async Task TinyFilesArrive(int size)
    {
        await Start(new(r => FakeServer.Serve(r, Content[..size]))).Run(default);
        Assert.Equal(Content[..size], File.ReadAllBytes(Target));
    }

    [Fact]
    public async Task OnePieceFailingIsAskedForAgain()
    {
        var failed = 0;
        var server = new FakeServer(r => r.Headers.Range?.Ranges.Single().From > 1 && Interlocked.Increment(ref failed) == 1 ? new(HttpStatusCode.ServiceUnavailable) : FakeServer.Serve(r, Content));
        var download = Start(server);
        download.Retrying += (_, _, _) => Assert.Fail("不该整个重来");
        await download.Run(default);
        Assert.Equal(Content, File.ReadAllBytes(Target));
    }

    [Fact]
    public async Task ItGivesUpAfterThreeRetriesAndLeavesNothing()
    {
        var reasons = new List<string>();
        var download = Start(new(_ => new(HttpStatusCode.NotFound)));
        download.Retrying += (_, _, reason) => reasons.Add(reason);
        var e = await Assert.ThrowsAsync<HttpRequestException>(() => download.Run(default));
        Assert.Equal("服务器返回 HTTP 404", e.Message);
        Assert.Equal(Enumerable.Repeat(e.Message, 3), reasons);
        Assert.Empty(Files);
    }

    [Fact]
    public async Task WrongContentIsNotKept()
    {
        Assert.Contains("SHA-256", (await Assert.ThrowsAsync<IOException>(() => Start(new(r => FakeServer.Serve(r, Content)), sha256: new('0', 64)).Run(default))).Message);
        await Assert.ThrowsAsync<InvalidDataException>(() => Start(new(r => FakeServer.Serve(r, Content)), check: _ => throw new InvalidDataException()).Run(default));
        Assert.Contains("安全大小", (await Assert.ThrowsAsync<IOException>(() => Start(new(r => FakeServer.Serve(r, Content)), limit: 1000).Run(default))).Message);
        Assert.Empty(Files);
    }

    [Fact]
    public async Task CancelingStopsAndLeavesNothing()
    {
        using var cancel = new CancellationTokenSource();
        var slots = new SemaphoreSlim(64);
        var download = Start(new(r => FakeServer.Serve(r, Content)), slots: slots);
        download.Progress += _ => cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => download.Run(cancel.Token));
        Assert.Empty(Files);
        Assert.Equal(64, slots.CurrentCount); // 占着的连接都还了
    }

    [Theory, InlineData("http://example.test/a.zip"), InlineData("https://user@example.test/a.zip")]
    public async Task OnlyHttpsIsUsed(string address)
    {
        var server = new FakeServer(r => FakeServer.Serve(r, Content));
        var e = await Assert.ThrowsAsync<IOException>(() => new Download(new(server), address, Target, _ => { }) { RetryWait = TimeSpan.Zero }.Run(default));
        Assert.Contains("HTTPS", e.Message);
        Assert.Equal(0, server.Requests);
    }

    [Fact]
    public async Task ARedirectAwayFromHttpsIsRefused()
    {
        // HttpClient 不肯从 HTTPS 跳去 HTTP 时，把那个 302 原样交回来。
        var e = await Assert.ThrowsAsync<IOException>(() => Start(new(_ => new(HttpStatusCode.Found) { Headers = { Location = new("http://example.test/a.zip") } })).Run(default));
        Assert.Contains("HTTPS", e.Message);
    }

    [Fact]
    public void AFreeConnectionTakesHalfOfWhatIsLeftOfTheSlowestPiece()
    {
        var pieces = new Pieces(1000 * 1024, 2);
        var first = pieces.All[0];
        pieces.Take(first, 100 * 1024);
        var rest = pieces.Split()!;
        Assert.Equal((750L * 1024, 1000L * 1024 - 1), (rest.Start, rest.End));
        Assert.Equal(0, pieces.Take(pieces.All[1], 300 * 1024).Count - 250 * 1024); // 分走以后多收的不写
        Assert.Null(new Pieces(1000, 1).Split());
    }

    [Fact]
    public void ConnectionsAreAddedWhileTheyHelp()
    {
        var acceleration = new Acceleration();
        var now = 0;
        int Next(long speed, int connections) => acceleration.Sample(speed, connections, now++);
        Assert.Equal([0, 0, 0, 0, Acceleration.Step], Enumerable.Range(0, 5).Select(_ => Next(100, 8)));
        var answers = Enumerable.Range(0, 12).Select(_ => Next(100, 12)).ToArray(); // 加了四条，一点没快
        Assert.All(answers, a => Assert.Equal(0, a));
        Assert.True(acceleration.Stopped);
    }
}
