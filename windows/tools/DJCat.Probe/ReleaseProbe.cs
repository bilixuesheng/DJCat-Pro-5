using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Windows.Automation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using static DJCat.Probe.ShellProbe;

namespace DJCat.Probe;

/// <summary>
/// 发布以后：旧版本真的从 GitHub 和镜像更新到刚发布的那一版。线上的服务端每小时才查一次，那时还不知道有这一版，
/// 所以更新接口由这里答复，说的和它以后说的一样。
/// </summary>
internal static class ReleaseProbe
{
    public static void Run(Target target, string shots, string package)
    {
        var version = Path.GetFileName(package)["DJCat-Pro-v".Length..^"-Windows-x86_64.zip".Length];
        var answer = new JsonObject
        {
            ["latest_version"] = version, ["update_note"] = "", ["sha256"] = UpdateProbe.Sha256(File.OpenRead(package)),
            ["url"] = $"https://github.com/bilixuesheng/DJCat-Pro-5/releases/download/v{version}/{Path.GetFileName(package)}",
        }.ToJsonString();
        var server = LocalServer.Build(8446);
        server.MapGet("/", () => Results.Text("""{"latest_version": "5.2.9", "update_note": ""}""", "application/json"));
        server.MapGet("/app-store/client-preview", () => Results.Text(answer, "application/json"));
        server.StartAsync().Wait();
        (target.Server, target.Releases) = ("https://localhost:8446", "");

        var ui = new Ui(target, shots, "release");
        ui.Start();
        ui.Find(UpdateProbe.Offer(version));
        ui.Tap("下载更新", ControlType.Button);
        Target.Wait("准备好了", () => ui.Exists("立即更新"), 600);
        ui.Save("ready");
        Check("没有改走更新服务器", !target.Log().Contains("改下整个包"));
        ui.Tap("立即更新", ControlType.Button);
        ui.Follow();
        ui.Save("updated");

        using var zip = ZipFile.OpenRead(package); // 里面也有文件夹的条目，没有文件名
        var published = zip.Entries.Where(e => e.Name != "").ToDictionary(e => e.FullName, e => UpdateProbe.Sha256(e.Open()));
        string[] ours = ["DJCatPro/", "updater.log"];
        var installed = Directory.GetFiles(target.Folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(target.Folder, f).Replace('\\', '/')).Where(f => !ours.Any(f.StartsWith)).ToArray();
        var wrong = installed.Where(f => published.GetValueOrDefault(f) != UpdateProbe.Sha256(new FileStream(Path.Combine(target.Folder, f), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))).Concat(published.Keys.Except(installed)).ToArray();
        Check("换成的和发布的一模一样", wrong.Length == 0, string.Join('、', wrong));
        Console.WriteLine(target.Log());
    }
}
