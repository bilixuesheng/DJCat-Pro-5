using System.IO.Compression;
using System.Net;
using System.Text.Json.Nodes;
using DJCat.Core.AppStore;

namespace DJCat.Core.Tests;

internal sealed class FakeApp : IRunningApp
{
    public bool HasExited { get; set; }
    public void Kill() => HasExited = true;
}

/// <summary>记下应用市场要 Windows 做的事。</summary>
internal sealed class FakeHost : IAppHost
{
    public List<string> Calls { get; } = [];
    public List<string> Running { get; } = [];
    public List<string> Linked { get; } = [];
    public Survivor[] Survivors { get; set; } = [];
    public bool NeedsAdministrator { get; set; }
    public bool DeclinesUac { get; set; }
    public Action? DuringUac { get; set; }
    public Exception? StartFails { get; set; }

    public IRunningApp? Start(string program, IReadOnlyList<string> arguments, string folder)
    {
        if (StartFails is not null) throw StartFails;
        Calls.Add($"start {Path.GetFileName(program)} {string.Join(' ', arguments)}".TrimEnd());
        return NeedsAdministrator ? null : new FakeApp();
    }

    public IRunningApp? StartElevated(string program, IReadOnlyList<string> arguments, string folder)
    {
        Calls.Add($"uac {Path.GetFileName(program)} {string.Join(' ', arguments)}".TrimEnd());
        DuringUac?.Invoke();
        return DeclinesUac ? null : new FakeApp();
    }

    public void Link(string source, string target)
    {
        File.Copy(source, target);
        Linked.Add(Path.GetFileName(source));
    }

    public void Focus(IRunningApp app) => Calls.Add("focus");
    public void Open(string address) => Calls.Add($"open {address}");
    public IReadOnlyList<string> ProgramsUnder(string folder) => Running.Contains(folder) ? [Path.Combine(folder, "app.exe")] : [];

    public IReadOnlyList<Survivor> CloseUnder(string folder)
    {
        Calls.Add($"close {Path.GetFileName(folder)}");
        Running.Remove(folder);
        return Survivors;
    }
}

/// <summary>假服务器：按请求给回应。</summary>
internal sealed class FakeServer(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
{
    private int _requests;

    public int Requests => _requests;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        Interlocked.Increment(ref _requests);
        await Task.Yield();
        var response = answer(request);
        response.RequestMessage ??= request;
        return response;
    }

    /// <summary>会分段的服务器。</summary>
    public static HttpResponseMessage Serve(HttpRequestMessage request, byte[] content)
    {
        if (request.Headers.Range?.Ranges.Single() is not { From: { } from, To: { } to }) return new(HttpStatusCode.OK) { Content = new ByteArrayContent(content) };
        if (from >= content.Length) return new(HttpStatusCode.RequestedRangeNotSatisfiable) { Content = new ByteArrayContent([]) { Headers = { ContentRange = new(content.Length) } } };
        to = Math.Min(to, content.Length - 1);
        return new(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(content[(int)from..((int)to + 1)]) { Headers = { ContentRange = new(from, to, content.Length) } } };
    }
}

internal static class Packages
{
    public static string Zip(this TemporaryFolder folder, string name = "root/app.exe", string content = "first", int attributes = 0)
    {
        var path = folder.File($"{Guid.NewGuid():N}.zip");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        var entry = archive.CreateEntry(name);
        if (attributes != 0) entry.ExternalAttributes = attributes;
        using var writer = new StreamWriter(entry.Open());
        writer.Write(content);
        return path;
    }

    public static StoreApp App(string version = "2.0.0", int id = 7, string folder = "demo", JsonObject? action = null, int revision = 1) => StoreApp.Listed(Json(version, id, folder, action, revision), _ => null, "x86_64")!;

    public static JsonObject Json(string version = "2.0.0", int id = 7, string folder = "demo", JsonObject? action = null, int revision = 1) => new()
    {
        ["id"] = id, ["name"] = "Demo", ["version"] = version, ["install_dir"] = folder, ["icon_url"] = "https://example.test/icon.png", ["manifest_revision"] = revision, ["open_action"] = action ?? Program("app.exe"),
        ["packages"] = new JsonObject { ["x86_64"] = new JsonObject { ["enabled"] = true } },
        ["presets"] = new JsonArray(new JsonObject { ["id"] = 3, ["title"] = "预设", ["description"] = "", ["action"] = Program("app.exe", "--lesson") }),
    };

    public static JsonObject Program(string target, params string[] arguments) => new() { ["type"] = "program", ["target"] = target, ["arguments"] = new JsonObject { ["args"] = new JsonArray([.. arguments.Select(a => (JsonNode)a)]) } };
}

/// <summary>记下问过什么，按 <see cref="Answer"/> 回答。</summary>
internal sealed class FakeMessages : IMessages
{
    public List<string> Asked { get; } = [];
    public bool Answer { get; set; } = true;

    public void Show(NoticeLevel level, string title, string text, int seconds) { }

    public Task<bool> Ask(string title, string text, string yes)
    {
        Asked.Add($"{title}：{text}");
        return Task.FromResult(Answer);
    }
}
