using System.Globalization;
using System.Text.Json.Nodes;
using DJCat.Core.Home;

namespace DJCat.Core.Schedule;

public enum IntervalUnit { Minute, Hour, Day }

/// <summary>从 <paramref name="Start"/> 起，每隔多久到一次点；与上次实际什么时候执行无关。</summary>
public sealed record Interval(int Count, IntervalUnit Unit, DateTime Start)
{
    public const int Most = 99999;
    public static readonly string[] UnitNames = ["分钟", "小时", "天"];
    private const string Format = "yyyy-MM-dd HH:mm:ss";
    private static readonly string[] Units = ["minute", "hour", "day"];
    private static readonly TimeSpan[] Lengths = [TimeSpan.FromMinutes(1), TimeSpan.FromHours(1), TimeSpan.FromDays(1)];

    private TimeSpan Step => Lengths[(int)Unit] * Count;

    public string StartText => Start.ToString(Format, CultureInfo.InvariantCulture);

    /// <summary>规则的写法，变了就是改过；与 Pro 5 存的相同。</summary>
    internal string Key => $"{StartText}|{Count}|{Units[(int)Unit]}";

    /// <summary><paramref name="after"/> 以后、到 <paramref name="now"/> 为止最近的那个到点；没有是 null。</summary>
    public DateTime? Latest(DateTime after, DateTime now)
    {
        if (now < Start) return null;
        var point = Start + (now - Start).Ticks / Step.Ticks * Step;
        return point > after ? point : null;
    }

    public DateTime Next(DateTime now) => now < Start ? Start : Start + ((now - Start).Ticks / Step.Ticks + 1) * Step;

    /// <summary>「每 2 小时 · 下次 今天 10:00」。</summary>
    public string Describe(DateTime now)
    {
        var next = Next(now);
        var day = (next.Date - now.Date).Days switch { 0 => "今天", 1 => "明天", _ => $"{next.Month}月{next.Day}日" };
        return $"每 {Count} {UnitNames[(int)Unit]} · 下次 {day} {next.ToString(next.Second == 0 ? "HH:mm" : "HH:mm:ss", CultureInfo.InvariantCulture)}";
    }

    internal static Interval Read(JsonObject task)
    {
        var o = task["interval"] as JsonObject ?? [];
        var unit = Array.IndexOf(Units, o.Text("unit").ToLowerInvariant());
        return new(Math.Clamp(o.Whole("value", 1), 1, Most), unit < 0 ? IntervalUnit.Day : (IntervalUnit)unit,
            DateTime.TryParseExact(task.Text("start"), "yyyy-M-d H:m:s", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) ? start : new(2000, 1, 1));
    }

    internal void Write(JsonObject task) => (task["interval"], task["start"]) = (new JsonObject { ["value"] = Count, ["unit"] = Units[(int)Unit] }, StartText);
}
