using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using DJCat.Core.Diagnostics;
using DJCat.Core.Storage;

namespace DJCat.Core.Tests;

public sealed class DiagnosticsTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 1, 20, 0, 0, 0, DateTimeKind.Utc);
    private readonly TemporaryFolder _temporary = new();
    private readonly DataFolder _folder;
    private readonly LogFiles _logs;

    public DiagnosticsTests()
    {
        _folder = new(_temporary.File("app"), _temporary.File("data"), false);
        Directory.CreateDirectory(_folder.App);
        Directory.CreateDirectory(_folder.Logs);
        _logs = new(_folder);
    }

    public void Dispose() => _temporary.Dispose();

    private static string Write(string path, double daysOld, int size = 1)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, new string('x', size));
        File.SetLastWriteTimeUtc(path, Now.AddDays(-daysOld));
        return path;
    }

    [Fact]
    public void LogsOlderThanTwoWeeksGo()
    {
        string[] old = [Write(_logs.PathFor(new(2026, 1, 6)), 14), Write(Path.Combine(_folder.App, "updater.log"), 20)];
        string[] kept = [Write(_logs.PathFor(new(2026, 1, 7)), 13), Write(Path.Combine(_folder.Logs, "readme.txt"), 100)];
        _logs.RemoveExpired(Now);
        Assert.DoesNotContain(old, File.Exists);
        Assert.All(kept, p => Assert.True(File.Exists(p)));
    }

    [Fact]
    public void LogsFromNextToTheProgramMoveIn()
    {
        var old = Path.Combine(_folder.App, "Log");
        Write(Path.Combine(old, "djcatpro日志_2026-01-01.log"), 1);
        _logs.Adopt();
        Assert.True(File.Exists(_logs.PathFor(new(2026, 1, 1))));
        Assert.False(Directory.Exists(old));

        var kept = Write(Path.Combine(old, "djcatpro日志_2026-01-01.log"), 1, 50);
        _logs.Adopt();
        Assert.True(File.Exists(kept));
        Assert.Equal(1, new FileInfo(_logs.PathFor(new(2026, 1, 1))).Length);
    }

    [Fact]
    public void ClearingSkipsTheLogBeingWritten()
    {
        Assert.Equal(0, _logs.ClearableSize);
        var current = Write(_logs.PathFor(new(2026, 1, 20)), 0, 30);
        Write(_logs.PathFor(new(2026, 1, 19)), 1, 100);
        Write(Path.Combine(_folder.App, "updater.log"), 3, 7);
        Assert.Equal(107, _logs.ClearableSize);
        _logs.Clear();
        Assert.Equal(0, _logs.ClearableSize);
        Assert.True(File.Exists(current));
    }

    // 报错上报。

    private static ErrorReports Reports(string server = "http://127.0.0.1:9/", string app = "/opt/DJCat", string home = "/home/student") => new(app, home, "6.0.0", () => new('a', 64), new(server));

    private static Exception Caught(Action action)
    {
        try { action(); }
        catch (Exception e) { return e; }
        throw new InvalidOperationException("没有抛出来");
    }

    private static string[] Places(JsonObject report) => [.. report["frames"]!.AsArray().Select(f => $"{f!["file"]}:{f["function"]}")];

    private static void Boom(string path) => throw new FileNotFoundException(path);
    private static T Generic<T>(string path) where T : new() { Boom(path); return new(); }
    private static async Task Later(string path)
    {
        await Task.Yield();
        await new Func<Task>(async () => { await Task.Yield(); Boom(path); })();
    }
    private static void Local(string path)
    {
        Inner();
        void Inner() => Boom(path);
    }

    [Fact]
    public void AReportSaysWhatWentWrongWithoutTheUsersName()
    {
        var report = Reports().Build(Caught(() => Boom("/home/student/Pictures/banner.png")));
        Assert.Equal(["machine_id", "client_version", "os", "exception_type", "message", "frames", "traceback"], report.Select(p => p.Key));
        Assert.Equal("System.IO.FileNotFoundException", (string)report["exception_type"]!);
        Assert.Equal("~/Pictures/banner.png", (string)report["message"]!);
        Assert.Contains("~/Pictures/banner.png", (string)report["traceback"]!);
        Assert.DoesNotContain("student", report.ToJsonString());
        Assert.Equal("app/DJCat.Core.Tests.DiagnosticsTests:Boom", Places(report)[^1]);
        Assert.True((int)report["frames"]!.AsArray()[^1]!["line"]! > 0);
    }

    [Fact]
    public async Task CompilerMadeNamesGoBackToTheMethodsTheyCameFrom()
    {
        const string me = "app/DJCat.Core.Tests.DiagnosticsTests";
        Assert.Equal([$"{me}:Caught", $"{me}:CompilerMadeNamesGoBackToTheMethodsTheyCameFrom", $"{me}:Generic", $"{me}:Boom"], Places(Reports().Build(Caught(() => Generic<List<int>>("a")))));
        Assert.Equal([$"{me}:Local", $"{me}:Local.Inner", $"{me}:Boom"], Places(Reports().Build(Caught(() => Local("a"))))[^3..]);
        var later = await Assert.ThrowsAsync<FileNotFoundException>(() => Later("a"));
        Assert.Equal([$"{me}:Later", $"{me}:Later", $"{me}:Boom"], Places(Reports().Build(later)).Where(p => p.StartsWith(me, StringComparison.Ordinal)).ToArray()[^3..]);
        // 没有接住的后台任务报的是套了一层的。
        Assert.Equal("System.IO.FileNotFoundException", (string)Reports().Build(new AggregateException(later))["exception_type"]!);
    }

    [Fact]
    public void PathsAreScrubbedLikePro5()
    {
        var answer = Golden.Load("diagnostics");
        var reports = Reports(app: (string)answer["app"]!, home: (string)answer["home"]!);
        foreach (var item in answer["scrub"]!.AsArray())
            Assert.Equal((string)item!["scrubbed"]!, (string)reports.Build(new InvalidOperationException((string)item["text"]!))["message"]!);
    }

    [Fact]
    public void DeepStacksFitTheServersLimits()
    {
        static void Recurse(int depth)
        {
            if (depth == 0) throw new InvalidOperationException("很深");
            Recurse(depth - 1);
        }
        var report = Reports().Build(Caught(() => Recurse(400)));
        Assert.Equal(ErrorReports.MaxFrames, report["frames"]!.AsArray().Count);
        Assert.EndsWith(".Recurse", Places(report)[^1]);
        Assert.Equal(ErrorReports.MaxTraceback, ((string)report["traceback"]!).Length);
        Assert.StartsWith("System.InvalidOperationException: 很深", (string)report["traceback"]!);
    }

    [Fact]
    public void EachPlaceIsSentOncePerRun()
    {
        var reports = Reports();
        Assert.NotNull(reports.Report(Caught(() => Boom("a"))));
        Assert.NotNull(reports.Report(Caught(() => Local("a"))));
        Exception Same() => Caught(() => Boom("b"));
        Assert.NotNull(reports.Report(Same()));
        Assert.Null(reports.Report(Same()));
        Assert.Null(new ErrorReports("/opt", "/home", "6", () => "", null).Report(Same()));
    }

    [Fact]
    public void ARunSendsAtMostTwenty()
    {
        var reports = Reports();
        static void Recurse(int depth)
        {
            if (depth == 0) throw new InvalidOperationException();
            Recurse(depth - 1);
        }
        Assert.Equal(ErrorReports.MaxPerRun, Enumerable.Range(0, ErrorReports.MaxPerRun + 5).Count(i => reports.Report(Caught(() => Recurse(i))) is not null));
    }

    /// <summary>答一个请求就走的服务端，返回收到的请求。</summary>
    private static async Task<string> Answer(TcpListener listener, string response)
    {
        using var client = await listener.AcceptTcpClientAsync();
        await using var stream = client.GetStream();
        var received = new MemoryStream();
        var buffer = new byte[65536];
        while (!Encoding.UTF8.GetString(received.ToArray()).Contains("\"traceback\"")) received.Write(buffer, 0, await stream.ReadAsync(buffer));
        await stream.WriteAsync(Encoding.ASCII.GetBytes(response));
        return Encoding.UTF8.GetString(received.ToArray());
    }

    [Fact]
    public async Task ReportsArePostedAndNeverFollowARedirect()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var address = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/error-reports";
        var received = Answer(listener, $"HTTP/1.1 302 Found\r\nLocation: {address}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
        await Reports(address).Report(Caught(() => Boom("a")))!.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.StartsWith("POST /error-reports ", await received);
        Assert.False(listener.Pending());
    }

    [Fact]
    public async Task ANetworkFailureIsSwallowed() => await Reports().Report(Caught(() => Boom("a")))!.WaitAsync(TimeSpan.FromSeconds(20));
}
