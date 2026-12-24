using System.Text.Json.Nodes;
using DJCat.Core.Home;
using DJCat.Core.Settings;

namespace DJCat.Core.AppStore;

/// <summary>Application Home Card：固定到主页的一个 Application 或它的一个 Application Preset，存在 <c>PinnedApplicationCards</c> 里。</summary>
/// <param name="Preset">0 是应用本身。</param>
/// <param name="Action">固定时的动作；目录没加载时才可能用到。</param>
/// <param name="IconPath">图片在缓存里的位置，由 <paramref name="IconUrl"/> 算出，文件不一定在。</param>
public sealed record PinnedCard(int App, int Preset, string Title, string Description, Json Action, string InstallFolder, string IconUrl, string IconPath)
{
    public const int Direct = 0;

    public string Key => $"app:{App}:{Preset}";

    /// <summary>编号不对、没有动作和重复的不算数。</summary>
    public static PinnedCard[] ReadAll(Json value)
    {
        return [.. (value.Node() as JsonArray ?? []).OfType<JsonObject>()
            .Where(o => o["action"] is JsonObject && o.Whole("app_id", 0) > 0 && o.Whole("preset_id", -1) >= Direct)
            .Select(o => new PinnedCard(o.Whole("app_id", 0), o.Whole("preset_id", 0), o.Text("title"), o.Text("description"), new(o["action"]!.ToJsonString()),
                o.Text("install_dir"), o.Text("icon_url"), o.Text("icon_path")))
            .DistinctBy(c => c.Key)];
    }

    public static Json WriteAll(IEnumerable<PinnedCard> cards) => new(new JsonArray([.. cards.Select(c => new JsonObject
    {
        ["app_id"] = c.App, ["preset_id"] = c.Preset, ["title"] = c.Title, ["description"] = c.Description, ["action"] = c.Action.Node(),
        ["install_dir"] = c.InstallFolder, ["icon_url"] = c.IconUrl, ["icon_path"] = c.IconPath,
    })]).ToJsonString());
}
