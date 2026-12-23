using System.Text.Json.Nodes;
using DJCat.Core.Settings;

namespace DJCat.Core.Home;

/// <summary>卡片图标：图标库里的一个（<see cref="Name"/>），或图标文件夹里的一张图（<see cref="File"/>）；应用的图标在应用市场的缓存里，写的是完整路径。</summary>
public sealed record CardIcon(string Name, string? File = null)
{
    public static CardIcon Read(JsonNode? node)
    {
        if (node is not JsonObject o) return new(IconLibrary.Fallback);
        if (o.Text("type") == "file" && FileName(o.Text("file")) is { Length: > 0 } file) return new(IconLibrary.Fallback, file);
        var name = o.Text("name");
        return new(IconLibrary.Contains(name) ? name : IconLibrary.Fallback);
    }

    public JsonObject Write() => File is null ? new() { ["type"] = "fluent", ["name"] = Name } : new() { ["type"] = "file", ["file"] = File };

    /// <summary>图片的完整路径；用图标库的是 null。只认文件夹里的，设置文件里写了别处的路径也只取文件名。</summary>
    public string? PathIn(string folder) => File is null or "." or ".." ? null : Path.Combine(folder, File);

    private static string FileName(string path) => path[(path.LastIndexOfAny(['/', '\\']) + 1)..];
}

/// <summary>Custom Home Card。</summary>
public sealed record CustomCard(string Id, string Title, string Description, CardIcon Icon, EquatableList<HomeAction> Actions)
{
    public const int LongestTitle = 40, LongestDescription = 120;

    public string Key => "custom:" + Id;

    /// <summary>没有标题或没有动作的不算数；ID 保证不重复。</summary>
    public static EquatableList<CustomCard> ReadAll(JsonNode? node)
    {
        var seen = new HashSet<string>();
        List<CustomCard> cards = [];
        foreach (var o in (node as JsonArray ?? []).OfType<JsonObject>())
        {
            var (title, actions, id) = (o.Text("title"), HomeAction.ReadAll(o["actions"]), o.Text("id"));
            if (title.Length == 0 || actions.Count == 0) continue;
            if (id.Length == 0 || !seen.Add(id)) seen.Add(id = HomeAction.NewId());
            cards.Add(new(id, Cut(title, LongestTitle), Cut(o.Text("description"), LongestDescription), CardIcon.Read(o["icon"]), actions));
        }
        return new(cards);
    }

    public static JsonArray WriteAll(IEnumerable<CustomCard> cards) => [.. cards.Select(c => c.Write())];

    private JsonObject Write() => new()
    {
        ["id"] = Id, ["title"] = Title, ["description"] = Description, ["icon"] = Icon.Write(), ["actions"] = new JsonArray([.. Actions.Select(a => a.Write())]),
    };

    private static string Cut(string text, int length) => text.Length <= length ? text : string.Concat(text.EnumerateRunes().Take(length));
}
