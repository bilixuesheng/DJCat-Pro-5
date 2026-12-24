using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DJCat.Core.Home;
using DJCat.Core.Network;

namespace DJCat.Core.AppStore;

/// <summary>Application Preset。</summary>
public sealed record StorePreset(int Id, string Title, string Description, JsonObject? Action)
{
    public static StorePreset[] ReadAll(JsonNode? node) =>
        [.. (node as JsonArray ?? []).OfType<JsonObject>().Where(o => o.Whole("id", 0) > 0).Select(o => new StorePreset(o.Whole("id", 0), o.Text("title"), o.Text("description"), o["action"] as JsonObject))];

    /// <summary>不靠安装的文件就能打开的动作，原样返回；别的是 null。</summary>
    public static JsonObject? Live(JsonObject? action) => (action?.Text("type").ToLowerInvariant(), action?.Text("target")) switch
    {
        ("url", { } target) when Web.Https(target) is not null => action,
        ("uri", { } target) when SafeNames.IsLiveProtocol(target) => action,
        _ => null,
    };
}

/// <summary>装在本机的一份 Application。</summary>
/// <param name="Manifest">安装清单原文。</param>
public sealed record InstalledApp(int Id, string Folder, JsonObject Manifest)
{
    public string Name { get; } = Manifest.Text("name");
    public string Version { get; } = Manifest.Text("version");
    public int Revision { get; } = StoreApp.RevisionOf(Manifest);
    /// <summary>只认文件夹现在的名字，不认清单里写的：清单被改过也不会删到别的文件夹。</summary>
    public string InstallFolder { get; } = Path.GetFileName(Folder);
    public JsonObject? OpenAction { get; } = Manifest["open_action"] as JsonObject;
    public StorePreset[] Presets { get; } = StorePreset.ReadAll(Manifest["presets"]);

    /// <summary>
    /// 目录加载以后一个 Preset 该执行哪个动作，详情页和主页卡片用同一套规则；执行不了是 null。以目录为准：目录里没有的失效，
    /// 能直接打开的链接照目录的，改对了马上生效；程序和别的协议照本机清单，它才对得上磁盘上的文件。
    /// </summary>
    public JsonObject? ActionFor(StorePreset? listed) => listed is null ? null : StorePreset.Live(listed.Action) ?? Own(listed.Id);

    /// <summary>目录还没加载时：先照本机清单，再照固定时存下的链接。</summary>
    public JsonObject? ActionFor(PinnedCard card) => Own(card.Preset) ?? StorePreset.Live(card.Action.Node() as JsonObject);

    private JsonObject? Own(int preset) => Presets.FirstOrDefault(p => p.Id == preset)?.Action;
}

/// <summary>应用市场里的一个 Application：目录里的信息，和本机装着的那一份合在一起。</summary>
public sealed partial class StoreApp
{
    private StoreApp(int id, JsonObject source, InstalledApp? installed) => (Id, Source, Installed, Presets) = (id, source, installed, StorePreset.ReadAll(source["presets"]));

    /// <summary>没有编号的不算数。</summary>
    public static StoreApp? Listed(JsonNode? node, Func<int, InstalledApp?> installed, string architecture)
    {
        if (node is not JsonObject o || IdOf(o) is not { } id) return null;
        var package = (o["packages"] as JsonObject)?[architecture] as JsonObject;
        var local = installed(id);
        var supported = package?.Flag("enabled") == true;
        return new(id, o, local)
        {
            IsListed = true, IsSupported = supported,
            Sha256 = package?.Text("sha256").ToLowerInvariant() is { } sum && Sum().IsMatch(sum) ? sum : null,
            // 只有版本号决定要不要重新下载；同一版本的改动由 ApplicationStore.SyncManifests 写进本机清单。
            HasUpdate = supported && local is not null && AppVersion.IsNewer(o.Text("version"), local.Version),
        };
    }

    /// <summary>目录里没有、只装在本机的。</summary>
    public static StoreApp Local(InstalledApp app) => new(app.Id, app.Manifest, app) { IsSupported = true };

    public int Id { get; }
    /// <summary>目录里的原文；目录里没有时是安装清单。</summary>
    public JsonObject Source { get; }
    public InstalledApp? Installed { get; }
    public StorePreset[] Presets { get; }
    public bool IsListed { get; private init; }
    /// <summary>有这台电脑能用的安装包。</summary>
    public bool IsSupported { get; private init; }
    public bool HasUpdate { get; private init; }
    public string? Sha256 { get; private init; }

    public string Name => Source.Text("name");
    public string Developer => Source.Text("developer");
    public string Description => Source.Text("description");
    public string Version => Source.Text("version");
    public string InstallFolder => Installed?.InstallFolder ?? Source.Text("install_dir");
    public string Icon => Source.Text("icon_url");
    public string Announcement => Source.Text("announcement");
    public int Downloads => Math.Max(0, Source.Whole("download_count", 0));
    public bool IsRecommended => IsListed && Source.Flag("recommended");
    /// <summary>没排过的在最后。</summary>
    public int RecommendedOrder => Source.Whole("recommended_order", int.MaxValue);

    /// <param name="search">小写。</param>
    public bool Matches(string search) => new[] { Name, Description, Developer }.Any(t => t.ToLowerInvariant().Contains(search));

    internal static int? IdOf(JsonObject o) => o.Whole("id", int.MinValue) is not int.MinValue and var id ? id : null;
    internal static int RevisionOf(JsonObject o) => Math.Max(1, o.Whole("manifest_revision", 1));

    [GeneratedRegex("^[0-9a-f]{64}$")] private static partial Regex Sum();
}

/// <summary>广告横幅里的一条。</summary>
/// <param name="App">按钮打开哪个应用；没有是 null。</param>
/// <param name="Address">按钮打开哪个网页；没有是 null。</param>
public sealed record Advertisement(string Title, string Description, string Image, int? App, string? Address)
{
    public static Advertisement[] ReadAll(JsonNode? node) => [.. (node as JsonArray ?? []).OfType<JsonObject>().Select(o =>
    {
        int? app = o.Whole("app_id", 0) is > 0 and var id ? id : null;
        var button = o.Text("button_type") is { Length: > 0 } type ? type : app is null ? "none" : "app";
        return new Advertisement(o.Text("title"), o.Text("description"), o.Text("image_url"), button == "app" ? app : null, button == "url" ? Web.Https(o.Text("button_url")) : null);
    })];
}
