using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows.Automation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Windows.Win32;
using static DJCat.Probe.ShellProbe;

namespace DJCat.Probe;

/// <summary>更新：从提示到「关于」里的更新卡片，真的下载、换掉程序文件夹、重新打开。新版本就是同一份程序多了一个文件。</summary>
internal static class UpdateProbe
{
    private const string Version = "6.0.0-pre.99", Marker = "new-version.txt", Program = "guarded.exe";

    /// <summary>查到新版本时右下角提示的标题。发布以后的探测也用它，改了说法两边一起变。</summary>
    internal static string Offer(string version) => $"检测到新版本: v{version}";

    public static void Run(Target target, string shots)
    {
        var package = Path.Combine(Path.GetTempPath(), "probe-update.zip");
        Pack(target.Folder, package);
        using var server = new Server(package);
        target.Server = Server.Address;
        Directory.CreateDirectory(target.Data);
        File.WriteAllText(target.SettingsFile, """{"Personalization": {"ThemeMode": "Light", "ThemeColorPreset": "系统蓝", "WindowTitle": "探测标题"}, "HomePage": {"SchemaVersion": 3}, "Compatibility": {"AntiPopupBlock": true, "AntiPopupBlockMode": "manual", "DisguisedProductName": "SmartClass 4"}}""");
        var current = FileVersionInfo.GetVersionInfo(Path.Combine(target.Folder, "djcat.exe")).ProductVersion!.Split('+')[0];
        var ui = new Ui(target, shots, "update");
        target.Start();
        ui.Follow(); // 先自己换上伪装产品名，它也要跟到新版本上

        Check("启动时查到就提示", Shows(Offer(Version)));
        ui.Save("offered");
        Check("侧边栏的「设置」上有点，「应用下载」上没有", ui.IsMarked("设置") && !ui.IsMarked("应用下载"));
        ui.Tap("更新日志", ControlType.Button);
        ui.Find($"发现新版本: v{Version}");
        ui.Save("notes");
        Check("日志比窗口长时能滚", ui.CanScroll);
        ui.Tap("CloseButton", ControlType.Button);
        Target.Wait("暂不更新就收起来", () => !ui.Exists($"发现新版本: v{Version}"));
        ui.Tap("设置", ControlType.RadioButton);
        ui.Go("关于");
        ui.Save("card");
        Check("走到更新卡片，提示就收起来", !ui.Exists(Offer(Version)));
        ui.Tap("更新日志", ControlType.Button);
        ui.Find($"发现新版本: v{Version}");
        ui.Tap("PrimaryButton", ControlType.Button); // 从日志里直接下载
        Target.Wait("看得到下了多少", () => Text($"正在下载 {Version}，") is not null);
        ui.Save("downloading");
        ui.Tap("取消", ControlType.Button);
        Target.Wait("取消了就回到原来的样子", () => Text($"可以更新到 {Version}") is { } card && card.StartsWith("© Copyright") && card.Contains($"Version {current}"));
        Target.Wait("下了一半的删掉", () => Leftover(target).Length == 0);

        // 切到别的页面照样在下，下好了再提示。
        ui.Tap("下载更新", ControlType.Button);
        ui.Tap("主页");
        Check("下好了提示", Shows($"{Version} 已准备好", 60));
        ui.Save("ready");

        // 有文件被占着：换不了，原来的版本再打开，说明原因。
        using (File.Create(Path.Combine(target.Folder, "held.txt")))
        {
            ui.Tap("立即更新", ControlType.Button);
            ui.Follow();
        }
        Check("没换成就说明原因", Shows("更新未完成") && Text("安装目录正被其他程序占用") is not null, string.Join('、', Texts()));
        ui.Save("failed");
        Check("还是原来的版本，设置也在", !File.Exists(Path.Combine(target.Folder, Marker)) && File.Exists(target.SettingsFile) && Siblings(target).Length == 0, string.Join('、', Siblings(target)));

        // 应用市场装的应用就在程序文件夹里，开着时先问一句再关掉。
        var app = Path.Combine(target.Data, "Program", "1", Program);
        Directory.CreateDirectory(Path.GetDirectoryName(app)!);
        StoreServer.Compile(app, "class Guarded { static void Main() { System.Threading.Thread.Sleep(-1); } }");
        using var running = Process.Start(new ProcessStartInfo(app) { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() })!;
        ui.Tap("设置");
        ui.Go("关于");
        Target.Wait("又查到新版本", () => ui.Exists("下载更新"));
        // 这回 GitHub 上也有这一版：只下变了的文件，没变的（好些正开着）用硬链接。
        server.Publish(target.Folder, package);
        var preparing = Stopwatch.StartNew();
        ui.Tap("下载更新", ControlType.Button);
        Target.Wait("准备好了", () => ui.Exists("立即更新"), 60);
        Console.WriteLine($"只下变了的文件，下载和准备：{preparing.Elapsed.TotalSeconds:F1} 秒");
        Check("只下了增量包", server.Packages is [var only] && only.EndsWith(".pack"), string.Join('、', server.Packages));
        var staged = Directory.GetDirectories(Path.Combine(target.Folder, "Updata")).Single();
        Check("拼出来的和完整的包一样", server.IsWhole(staged));
        Check("没变的不占地方", Links(Path.Combine(staged, "DJCat.Core.dll")) == 2 && Links(Path.Combine(staged, "djcat.exe")) == 1);
        ui.Save("card-ready");
        ui.Tap("立即更新", ControlType.Button);
        ui.Find("安装更新", ControlType.Button);
        Check("说清楚会关掉哪个", Text(Program) is not null, string.Join('、', Texts()));
        ui.Save("ask");
        var clock = Stopwatch.StartNew();
        ui.Tap("安装更新", ControlType.Button);
        ui.Follow();
        Console.WriteLine($"点下去到新版本打开：{clock.Elapsed.TotalSeconds:F1} 秒");
        ui.Save("updated");
        Check("换上了新版本", File.Exists(Path.Combine(target.Folder, Marker)) && !File.Exists(Path.Combine(target.Folder, "held.txt")));
        Check("新版本也换上了伪装产品名", FileVersionInfo.GetVersionInfo(Path.Combine(target.Folder, "djcat.exe")).ProductName == "SmartClass 4" && !ui.Exists("立即恢复"));
        Check("开着的应用关掉了，装好的应用和设置都还在", running.HasExited && File.Exists(app) && $"{ui.Saved("Personalization", "WindowTitle")}" == "探测标题");
        Target.Wait("旧版本和更新包都清掉了", () => Siblings(target).Length == 0 && Leftover(target).Length == 0, 30);
        Check("还能再更新", File.Exists(Path.Combine(target.Folder, "updater.exe")));
        QuitFromTray(target);

        string[] Texts() => [.. AutomationElement.FromHandle(ui.Window).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)).Cast<AutomationElement>().Select(t => t.Current.Name)];
        string? Text(string part) => Texts().FirstOrDefault(t => t.Contains(part));
        bool Shows(string text, double seconds = 15)
        {
            try { return Target.Wait(text, () => ui.Exists(text), seconds); }
            catch (ProbeFailed) { return false; }
        }
    }

    /// <summary>程序文件夹旁边的 .new 和 .backup。</summary>
    private static string[] Siblings(Target target) => [.. Directory.GetDirectories(Path.GetDirectoryName(target.Folder)!).Select(d => Path.GetFileName(d)!).Where(name => name.StartsWith($"{Path.GetFileName(target.Folder)}."))];

    /// <summary>有几个路径指到这个文件。</summary>
    private static uint Links(string path)
    {
        using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return PInvoke.GetFileInformationByHandle(file, out var info) ? info.nNumberOfLinks : 0;
    }

    internal static string Sha256(Stream content)
    {
        using (content) return Convert.ToHexStringLower(SHA256.HashData(content));
    }

    private static string[] Leftover(Target target) => Path.Combine(target.Folder, "Updata") is var folder && Directory.Exists(folder) ? Directory.GetFileSystemEntries(folder) : [];

    private static void Pack(string folder, string package)
    {
        File.Delete(package);
        using var zip = ZipFile.Open(package, ZipArchiveMode.Create);
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetRelativePath(folder, file).Replace('\\', '/');
            if (!name.StartsWith("DJCatPro/")) zip.CreateEntryFromFile(file, $"DJCat-Pro/{name}", CompressionLevel.Fastest);
        }
        using var marker = new StreamWriter(zip.CreateEntry($"DJCat-Pro/{Marker}").Open());
        marker.Write(Version);
    }

    /// <summary>更新接口和更新包；包给得慢一点，看得清下载的过程。</summary>
    private sealed class Server : IDisposable
    {
        public const string Address = "https://localhost:8445";
        private readonly WebApplication _app = LocalServer.Build(8445);
        private readonly ConcurrentDictionary<string, byte[]> _release = [];
        private readonly ConcurrentQueue<string> _packages = [];
        private Dictionary<string, string> _files = [];

        /// <summary>从发布里下过的包。</summary>
        public string[] Packages => [.. _packages.Distinct()];

        public Server(string package)
        {
            string sha256;
            using (var file = File.OpenRead(package)) sha256 = Convert.ToHexStringLower(SHA256.HashData(file));
            Console.WriteLine($"更新包 {new FileInfo(package).Length >> 20} MB");
            const string notes = "> [!IMPORTANT]\n> 这一版只给探测用。\n\n### 功能更新 ✨\n\n- 「关于」里可以更新，下载时切到别的页面照样继续\n- 更新日志点了才弹出来\n- 应用市场里有更新时，侧边栏上有个点\n- 电教猫有新版本时，「设置」上也有个点\n- 重装以后，反弹窗拦截自己恢复，不用再点一次\n\n### 问题修复 🐛\n\n- 修复没换成时软件不再打开的问题\n- 修复开机静默启动时自动任务执行两遍的问题\n- 修复右下角的提示互相顶走的问题";
            _app.MapGet("/", () => Results.Text(new JsonObject { ["latest_version"] = "5.2.9", ["update_note"] = "" }.ToJsonString(), "application/json"));
            _app.MapGet("/app-store/client-preview", () => Results.Text(new JsonObject { ["latest_version"] = Version, ["update_note"] = notes, ["url"] = $"{Address}/package.zip", ["sha256"] = sha256 }.ToJsonString(), "application/json"));
            _app.MapGet("/package.zip", () => Results.Stream(new Slow(package), "application/zip", enableRangeProcessing: true));
            _app.MapGet($"/releases/download/v{Version}/{{name}}", (string name) =>
            {
                if (!_release.TryGetValue(name, out var content)) return Results.NotFound();
                if (!name.EndsWith(".txt")) _packages.Enqueue(name);
                return Results.File(content, "application/octet-stream", enableRangeProcessing: true);
            });
            _app.StartAsync().Wait();
        }

        /// <summary>把整个的包也发布成一个 Release：增量包和清单。</summary>
        public void Publish(string current, string package)
        {
            using var whole = ZipFile.OpenRead(package);
            _files = whole.Entries.ToDictionary(e => e.FullName["DJCat-Pro/".Length..], e => Sha256(e.Open()));
            using var zip = new MemoryStream();
            using (var changes = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var name in _files.Keys.Where(name => name == "djcat.exe" || !File.Exists(Path.Combine(current, name))))
                {
                    using Stream from = whole.GetEntry($"DJCat-Pro/{name}")!.Open(), to = changes.CreateEntry(name).Open();
                    from.CopyTo(to);
                }
                using var list = new StreamWriter(changes.CreateEntry("files.txt").Open());
                foreach (var (name, sha256) in _files) list.Write($"{sha256}  {name}\n");
            }
            var prefix = $"DJCat-Pro-v{Version}-Windows-x86_64";
            _release[$"Update-v{Version}-Windows-x86_64.pack"] = zip.ToArray();
            _release["SHA256SUMS.txt"] = Encoding.ASCII.GetBytes($"{new string('0', 64)}  {prefix}.zip\n{Sha256(new MemoryStream(zip.ToArray()))}  Update-v{Version}-Windows-x86_64.pack\n");
        }

        public bool IsWhole(string folder) => Directory.GetFiles(folder, "*", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(folder, f).Replace('\\', '/'), f => Sha256(File.OpenRead(f))) is var files
            && files.Count == _files.Count && files.All(f => _files.GetValueOrDefault(f.Key) == f.Value);

        public void Dispose() => _app.StopAsync().Wait(2000);

        private sealed class Slow(string file) : FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)
        {
            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
            {
                await Task.Delay(30, cancel);
                return await base.ReadAsync(buffer, cancel);
            }
        }
    }
}
