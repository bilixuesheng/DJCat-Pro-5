using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DJCat.Core.Home;
using DJCat.Core.Settings;

namespace DJCat.Core.Schedule;

/// <summary>一条自动任务做到哪了。</summary>
/// <param name="Rule">按哪条间隔规则算的，变了就从头算起。</param>
/// <param name="Since">从什么时候起算。</param>
/// <param name="LastDue">做到了哪个到点。</param>
/// <param name="Wallpaper">轮换到的那张壁纸。</param>
/// <param name="WallpaperNext">轮换到的那张被移出了列表，下次从这张开始。</param>
public sealed record TaskState(string Rule = "", DateTimeOffset? Since = null, DateTimeOffset? LastDue = null, string Wallpaper = "", string WallpaperNext = "");

/// <summary>按任务 ID 记着的 <see cref="TaskState"/>；和任务列表分开存，做一次不用改写任务列表。</summary>
public sealed class TaskStates
{
    private readonly Setting<Json> _setting;
    private Dictionary<string, TaskState> _states = [];

    public TaskStates(Setting<Json> setting)
    {
        _setting = setting;
        setting.Follow(json =>
        {
            _states = (json.Node() as JsonObject ?? []).Where(p => p.Value is JsonObject).ToDictionary(p => p.Key, p => Read((JsonObject)p.Value!));
            Changed?.Invoke();
        });
    }

    public event Action? Changed;

    public TaskState this[string id]
    {
        get => _states.GetValueOrDefault(id) ?? new();
        set
        {
            if (this[id] == value) return;
            var states = new Dictionary<string, TaskState>(_states) { [id] = value };
            Save(states);
        }
    }

    /// <summary>删掉的任务不留。</summary>
    internal void Keep(IEnumerable<string> ids)
    {
        var kept = _states.IntersectBy(ids, s => s.Key).ToDictionary();
        if (kept.Count < _states.Count) Save(kept);
    }

    private void Save(Dictionary<string, TaskState> states) => _setting.Value = new(new JsonObject(states.Where(s => s.Value != new TaskState()).Select(s => KeyValuePair.Create(s.Key, (JsonNode?)Write(s.Value)))).ToJsonString());

    private static TaskState Read(JsonObject o) => new(o.Text("rule"), Moment(o["since"]), Moment(o["lastDue"]), o.Text("wallpaper"), o.Text("wallpaperNext"));

    private static DateTimeOffset? Moment(JsonNode? node) => node?.GetValueKind() == JsonValueKind.String && DateTimeOffset.TryParse(node.GetValue<string>(), CultureInfo.InvariantCulture, out var at) ? at : null;

    private static JsonObject Write(TaskState state)
    {
        var o = new JsonObject();
        if (state.Rule.Length > 0) o["rule"] = state.Rule;
        if (state.Since is { } since) o["since"] = Text(since);
        if (state.LastDue is { } due) o["lastDue"] = Text(due);
        if (state.Wallpaper.Length > 0) o["wallpaper"] = state.Wallpaper;
        if (state.WallpaperNext.Length > 0) o["wallpaperNext"] = state.WallpaperNext;
        return o;

        static string Text(DateTimeOffset at) => at.ToString(at.Ticks % TimeSpan.TicksPerSecond == 0 ? "yyyy-MM-ddTHH:mm:sszzz" : "yyyy-MM-ddTHH:mm:ss.ffffffzzz", CultureInfo.InvariantCulture); // Python 的 isoformat 就这么写
    }
}
