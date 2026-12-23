using System.Globalization;
using System.Text.Json.Nodes;
using DJCat.Core.Home;
using DJCat.Core.Settings;

namespace DJCat.Core.Schedule;

/// <summary>到点要做的一件事：哪几天、几点。</summary>
public abstract record ScheduledTask(string Name, TimeSpan Time, EquatableList<int> Weeks, bool Enabled)
{
    public const string Unnamed = "未命名任务";
    public static readonly EquatableList<int> EveryDay = new([0, 1, 2, 3, 4, 5, 6]);

    public string TimeText => Time.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);

    /// <summary>卡片上名字下面的那句话。</summary>
    public virtual string Summary => $"触发时间: {TimeText}";

    /// <summary>凭什么认出是同一条；一模一样的两条各做各的。</summary>
    internal virtual object Identity => this;

    /// <summary>这一天要不要执行；<see cref="Weeks"/> 里 0 是星期一。</summary>
    internal bool IsOn(DateTime day) => Enabled && Weeks.Contains(((int)day.DayOfWeek + 6) % 7);

    /// <summary>四项共有的：名字、时间、星期和开关。时间读不懂的当作关着，不会在零点执行。</summary>
    internal static (string Name, TimeSpan Time, EquatableList<int> Weeks, bool Enabled) ReadCommon(JsonObject o)
    {
        var valid = TimeSpan.TryParseExact(o.Text("time"), @"h\:m\:s", CultureInfo.InvariantCulture, out var time);
        return (o.Text("name") is { Length: > 0 } name ? name : Unnamed, time,
            new((o["weeks"] as JsonArray ?? []).Select(w => w.Whole(-1)).Where(w => w is >= 0 and < 7).Distinct().Order()), valid && o.Flag("enabled"));
    }

    protected JsonObject WriteCommon() => new()
    {
        ["name"] = Name, ["time"] = TimeText, ["weeks"] = new JsonArray([.. Weeks.Select(w => (JsonNode)w)]), ["enabled"] = Enabled,
    };
}

/// <summary>设置里的一类任务和它的总开关。改动当场写进设置，新任务排在最前。</summary>
public sealed class TaskList<T> where T : class
{
    private readonly Setting<Json> _setting;
    private readonly Func<T, JsonObject> _write;

    public TaskList(Setting<Json> setting, Setting<bool> enabled, Func<JsonObject, T?> read, Func<T, JsonObject> write)
    {
        (_setting, Enabled, _write) = (setting, enabled, write);
        setting.Follow(json => All = [.. (json.Node() as JsonArray ?? []).OfType<JsonObject>().Select(read).OfType<T>()]);
    }

    /// <summary>总开关。</summary>
    public Setting<bool> Enabled { get; }

    public IReadOnlyList<T> All { get; private set; } = [];

    public void Add(T task) => Save([task, .. All]);
    public void Replace(int index, T task) => Save([.. All.Select((t, i) => i == index ? task : t)]);
    public void Remove(int index) => Save([.. All.Where((_, i) => i != index)]);

    private void Save(IEnumerable<T> tasks) => _setting.Value = new(new JsonArray([.. tasks.Select(_write)]).ToJsonString());
}
