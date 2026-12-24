using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using DJCat.Core.Update;

namespace DJCat.Core.Tests;

public sealed class IncrementalUpdateTests : IDisposable
{
    private const string Root = "https://api.test", Releases = "https://github.test/releases", Mirror = "https://mirror.test/", Another = "https://another.test/", Preview = "6.0.0-pre.2";
    private static readonly RSA Key = RSA.Create(2048), Stranger = RSA.Create(2048);
    private static readonly Dictionary<string, string> Old = new() { ["djcat.exe"] = "old program", ["updater.exe"] = "updater", ["DJCat.Core.dll"] = "old core", ["Assets/home.png"] = "home" };
    private static readonly Dictionary<string, string> New = new(Old) { ["djcat.exe"] = "new program", ["DJCat.Core.dll"] = "new core" };

    private readonly TemporaryFolder _temporary = new();
    private readonly FakeHost _host = new();
    private readonly Dictionary<string, byte[]> _pages = [];
    private readonly List<string> _asked = [];

    public IncrementalUpdateTests()
    {
        SynchronizationContext.SetSynchronizationContext(new OneAtATime());
        Write(App, Old);
        Write(App, new() { ["DJCatPro/UserConfig.json"] = "mine" });
    }

    private string App => _temporary.File("DJCat Pro");

    public void Dispose()
    {
        SynchronizationContext.SetSynchronizationContext(null);
        _temporary.Dispose();
    }

    private static void Write(string folder, Dictionary<string, string> files)
    {
        foreach (var (name, content) in files)
        {
            var path = Path.Combine(folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }
    }

    private static Dictionary<string, string> Read(string folder) => Directory.GetFiles(folder, "*", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(folder, f).Replace('\\', '/'), File.ReadAllText);

    private static string Sums(IEnumerable<KeyValuePair<string, byte[]>> files) => string.Concat(files.Select(f => $"{Convert.ToHexStringLower(SHA256.HashData(f.Value))}  {f.Key}\n"));

    private static byte[] Zip(IEnumerable<KeyValuePair<string, byte[]>> files)
    {
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, content) in files)
            {
                using var entry = archive.CreateEntry(name).Open();
                entry.Write(content);
            }
        return zip.ToArray();
    }

    /// <summary>在一个来源上发布一版。</summary>
    /// <param name="changes">增量包里带的文件。</param>
    private void Publish(string source, string version, Dictionary<string, string>? content = null, string[]? changes = null, RSA? key = null, bool latest = true)
    {
        var files = (content ?? New).ToDictionary(f => f.Key, f => Encoding.UTF8.GetBytes(f.Value));
        var name = $"DJCat-Pro-v{version}-Windows-x86_64";
        var packages = new Dictionary<string, byte[]>
        {
            [$"{name}.zip"] = Zip(files),
            [$"{name}-update.zip"] = Zip([.. files.Where(f => (changes ?? ["djcat.exe", "updater.exe", "DJCat.Core.dll"]).Contains(f.Key)), new("files.txt", Encoding.UTF8.GetBytes(Sums(files)))]),
            [$"{name}-Setup.exe"] = [1],
        };
        var list = Encoding.ASCII.GetBytes(Sums(packages));
        packages["SHA256SUMS.txt"] = list;
        packages["SHA256SUMS.txt.sig"] = Encoding.ASCII.GetBytes(Convert.ToBase64String((key ?? Key).SignData(list, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) + "\n");
        foreach (var (file, bytes) in packages)
        {
            _pages[$"{source}{Releases}/download/v{version}/{file}"] = bytes;
            if (latest) _pages[$"{source}{Releases}/latest/download/{file}"] = bytes;
        }
    }

    /// <summary>更新服务器上的正式版和整个的包。</summary>
    private void Serve(string version, string note = "")
    {
        _pages[Root + "/"] = Encoding.UTF8.GetBytes(new JsonObject { ["latest_version"] = version, ["update_note"] = note }.ToJsonString());
        _pages[UpdateApi.Package] = Zip(New.Append(new("whole.txt", "")).Select(f => KeyValuePair.Create(f.Key, Encoding.UTF8.GetBytes(f.Value))));
    }

    /// <summary>这一次真的去下过的包，去掉来源。</summary>
    private string[] Downloads()
    {
        lock (_asked) return [.. _asked.Where(a => a.EndsWith(".zip")).Select(a => a[(a.LastIndexOf('/') + 1)..]).Distinct()];
    }

    private HttpClient Http => new(new FakeServer(request =>
    {
        var address = request.RequestUri!.AbsoluteUri;
        lock (_asked) _asked.Add(address);
        return _pages.TryGetValue(address, out var content) ? FakeServer.Serve(request, content) : throw new HttpRequestException("连不上");
    }));

    private Mirrors Sources => new(Http, Releases, ["", Mirror, Another], Key.ExportSubjectPublicKeyInfoPem()) { Patience = TimeSpan.FromMilliseconds(200) };

    private UpdateApi Api(string current) => new(Http, Sources, Root, current) { RetryWait = TimeSpan.Zero };

    private async Task<UpdateSession> Download(string current = "6.0.0")
    {
        var session = new UpdateSession(Api(current), Sources, Http, new(App), _host, new FakeMessages(), TimeProvider.System);
        await session.Check();
        Assert.Equal(UpdateStep.Available, session.Step);
        await session.Download();
        return session;
    }

    /// <summary>拼好交给更新器的那个文件夹。</summary>
    private string Staged => Assert.Single(Directory.GetFileSystemEntries(Path.Combine(App, "Updata")));

    [Fact]
    public async Task OnlyChangedFilesAreDownloadedAndTheFolderIsComplete()
    {
        Publish("", "6.0.1");

        var session = await Download();

        Assert.Equal((UpdateStep.Ready, ""), (session.Step, session.Problem));
        Assert.Equal(["DJCat-Pro-v6.0.1-Windows-x86_64-update.zip"], Downloads());
        Assert.Equal(New, Read(Staged));
        Assert.Equal(["home.png", "updater.exe"], _host.Linked.Order());

        await session.Install();
        Assert.EndsWith(Staged, _host.Calls.Last());
    }

    [Fact]
    public async Task TheProgramItselfIsNeverLinked() // 反弹窗拦截会原地改写它
    {
        Publish("", "6.0.1", new(New) { ["djcat.exe"] = Old["djcat.exe"] });

        await Download();

        Assert.DoesNotContain("djcat.exe", _host.Linked);
    }

    [Fact]
    public async Task MirrorsAloneAreEnough()
    {
        Publish(Mirror, "6.0.1");

        Assert.Equal(UpdateStep.Ready, (await Download()).Step);
        Assert.Equal(New, Read(Staged));
    }

    [Fact]
    public async Task ListSignedBySomeoneElseIsNotAdopted()
    {
        Publish(Mirror, "9.9.9", key: Stranger);
        Assert.Null(await Sources.Latest(default));

        Publish("", "6.0.1");
        Assert.Equal("6.0.1", (await Sources.Latest(default))!.Version);
    }

    [Fact]
    public async Task StaleMirrorDoesNotHideTheNewVersion()
    {
        Publish(Mirror, "6.0.0");
        Publish(Another, "6.0.1");

        Assert.Equal("6.0.1", (await Sources.Latest(default))!.Version);
    }

    [Fact]
    public async Task PreviewCannotPassAsTheLatestRelease()
    {
        Publish(Mirror, "6.1.0-pre.1");
        Publish("", "6.0.1");

        Assert.Equal("6.0.1", (await Sources.Latest(default))!.Version);
    }

    [Fact]
    public async Task AlteredPackageIsReplacedByTheNextSource()
    {
        Publish(Mirror, "6.0.1");
        Publish(Another, "6.0.1");
        _pages[$"{Mirror}{Releases}/download/v6.0.1/DJCat-Pro-v6.0.1-Windows-x86_64-update.zip"][40] ^= 1;

        Assert.Equal(UpdateStep.Ready, (await Download()).Step);
        Assert.Equal(["DJCat-Pro-v6.0.1-Windows-x86_64-update.zip"], Downloads());
        Assert.Equal(New, Read(Staged));
    }

    [Fact]
    public async Task WholePackageOfTheReleaseIsUsedWhenAChangedFileIsMissing()
    {
        Publish("", "6.0.1", changes: ["djcat.exe", "updater.exe"]);

        Assert.Equal(UpdateStep.Ready, (await Download()).Step);
        Assert.Equal(["DJCat-Pro-v6.0.1-Windows-x86_64-update.zip", "DJCat-Pro-v6.0.1-Windows-x86_64.zip"], Downloads());
        Assert.Equal(New, Read(Staged));
    }

    [Fact]
    public async Task UpdateServerTakesOverWhenTheReleaseCannotBeDownloaded()
    {
        Publish("", "6.0.1");
        Serve("6.0.1");
        foreach (var package in _pages.Keys.Where(p => p.StartsWith(Releases) && p.EndsWith(".zip")).ToArray()) _pages.Remove(package);

        Assert.Equal(UpdateStep.Ready, (await Download()).Step);
        Assert.True(File.Exists(Path.Combine(Staged, "whole.txt")));
    }

    [Fact]
    public async Task UpdateServerThatIsStillBehindIsNotInstalledFrom()
    {
        Publish("", "6.0.1");
        Serve("6.0.0");
        foreach (var package in _pages.Keys.Where(p => p.StartsWith(Releases) && p.EndsWith(".zip")).ToArray()) _pages.Remove(package);

        var session = await Download();

        Assert.Equal(UpdateStep.Available, session.Step);
        Assert.Contains("更新服务器上还没有这个版本", session.Problem);
        Assert.False(Directory.Exists(Path.Combine(App, "Updata")));
    }

    [Fact]
    public async Task PreviewIsUpdatedPiecemealFromItsOwnRelease()
    {
        Serve("5.2.9");
        Publish("", Preview, latest: false);
        _pages[Root + "/app-store/client-preview"] = Encoding.UTF8.GetBytes(new JsonObject { ["latest_version"] = Preview, ["update_note"] = "", ["url"] = "https://store.test/pre.zip", ["sha256"] = new string('0', 64) }.ToJsonString());

        Assert.Equal(UpdateStep.Ready, (await Download("6.0.0-pre.1")).Step);
        Assert.Equal([$"DJCat-Pro-v{Preview}-Windows-x86_64-update.zip"], Downloads());
        Assert.Equal(New, Read(Staged));
    }

    [Theory]
    [InlineData("6.0.1", "- 新的")]
    [InlineData("6.0.0", "")] // 更新接口还是上一版：不能把旧的日志当成新的
    public async Task NotesComeFromTheUpdateServerOnlyForTheSameVersion(string served, string notes)
    {
        Publish("", "6.0.1");
        Serve(served, "- 新的");

        var release = await Api("6.0.0").Newer(default);

        Assert.Equal(("6.0.1", notes), (release!.Version, release.Notes));
    }

    [Theory]
    [InlineData("../evil.dll")]
    [InlineData("/evil.dll")]
    [InlineData("DJCatPro/UserConfig.json")]
    [InlineData("Updata/x")]
    public async Task PathsThatAreNotTheProgramAreRefused(string name)
    {
        Serve("6.0.1");
        Publish("", "6.0.1", new(New) { [name] = "x" });

        Assert.Equal(UpdateStep.Ready, (await Download()).Step);
        Assert.True(File.Exists(Path.Combine(Staged, "whole.txt"))); // 改下了整个包
        Assert.Equal("mine", File.ReadAllText(Path.Combine(App, "DJCatPro", "UserConfig.json")));
    }
}
