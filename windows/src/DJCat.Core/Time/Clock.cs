using System.Globalization;
using DJCat.Core.Settings;

namespace DJCat.Core.Time;

/// <summary>三类 Scheduled Task。<paramref name="Key"/> 是「不偏移」里存的名字。</summary>
public sealed record ScheduledTaskKind(string Key, string Name)
{
    public static readonly ScheduledTaskKind Broadcast = new("broadcast", "定时播报");
    public static readonly ScheduledTaskKind HomeCard = new("home-card", "自动任务");
    public static readonly ScheduledTaskKind Shutdown = new("shutdown", "定时关机");
    public static readonly ScheduledTaskKind[] All = [Broadcast, HomeCard, Shutdown];
}

/// <summary>
/// “现在几点”的唯一来源，时间都是本地时间，理由见 docs/adr/0012。只在界面线程上用。
/// 校准过以后跟着计数器走而不是系统时钟：有人改了 Windows 时间，这里不跳。Windows 的计数器睡眠和休眠时照样走。
/// </summary>
public sealed class Clock
{
    private readonly TimeSettings _settings;
    private readonly TimeProvider _system;
    private (DateTimeOffset Time, long Timestamp)? _anchor;
    private OffsetRules _rules;

    public Clock(TimeSettings settings, TimeProvider system)
    {
        (_settings, _system) = (settings, system);
        _rules = Rules;
        settings.OffsetEnabled.Changed += _ => Rebase();
        settings.DailyDriftEnabled.Changed += _ => Rebase();
        settings.DailyDrift.Changed += _ => Rebase();
    }

    /// <summary>Calibrated Time：校准过就是标准时间，否则是系统时间。</summary>
    public DateTime Now => Local(Utc);

    public DateTime SystemNow => Local(_system.GetUtcNow());

    /// <summary>标准时间比系统时间快多少；没校准过是空的。</summary>
    public TimeSpan? Deviation => _anchor is null ? null : Utc - _system.GetUtcNow();

    /// <summary>这一天的 Time Offset（秒）；开关关着时是冻结的那个值，设置页显示它。</summary>
    public double OffsetOn(DateTime day) => OffsetUnder(_rules, day);

    /// <summary>Calibrated Time 为 <paramref name="calibrated"/> 时，学校的铃声时间。</summary>
    public DateTime BellTime(DateTime calibrated) => _rules.Enabled ? calibrated + TimeSpan.FromSeconds(OffsetOn(calibrated)) : calibrated;

    /// <summary>这一类 Scheduled Task 按哪个时间匹配：Bell Time，设成不偏移的按 Calibrated Time。</summary>
    public DateTime ScheduledTaskTime(ScheduledTaskKind kind, DateTime calibrated) =>
        _settings.OffsetExemptions.Value.Contains(kind.Key) ? calibrated : BellTime(calibrated);

    public DateTime ScheduledTaskNow(ScheduledTaskKind kind) => ScheduledTaskTime(kind, Now);

    /// <summary>到这几个时间里最近的那个整秒还要多久。多等 2 毫秒：定时器偶尔早到，落在整秒之前会把这一秒当成上一秒。</summary>
    public static TimeSpan UntilNextSecond(params DateTime[] moments) =>
        TimeSpan.FromMilliseconds(Math.Ceiling(moments.Min(m => TimeSpan.TicksPerSecond - m.Ticks % TimeSpan.TicksPerSecond) / (double)TimeSpan.TicksPerMillisecond) + 2);

    /// <summary>用户填的偏移是今天的值：填回原数，也从今天重新算起。</summary>
    public void SetOffset(double seconds)
    {
        _settings.Offset.Value = seconds;
        _settings.OffsetDate.Value = Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    /// <summary>计数器读数为 <paramref name="timestamp"/> 的那一刻，标准时间是 <paramref name="time"/>。</summary>
    public void Calibrate(DateTimeOffset time, long timestamp) => _anchor = (time, timestamp);

    public void Forget() => _anchor = null;

    private DateTimeOffset Utc => _anchor is var (time, timestamp) ? time + _system.GetElapsedTime(timestamp) : _system.GetUtcNow();

    internal DateTime Local(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, _system.LocalTimeZone).DateTime;

    /// <summary>给本地时间带上时区，存进设置用。</summary>
    internal DateTimeOffset Zoned(DateTime local) => new(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), _system.LocalTimeZone.GetUtcOffset(local));

    /// <summary>规则一改就按改之前的规则算出今天的值、从今天重新起算：关着的日子不累计，改每日量也不回头重算。</summary>
    private void Rebase()
    {
        var today = OffsetOn(Now);
        _rules = Rules;
        SetOffset(today);
    }

    private double OffsetUnder(OffsetRules rules, DateTime day)
    {
        var offset = _settings.Offset.Value;
        if (rules is { Enabled: true, DriftEnabled: true } && DateTime.TryParseExact(_settings.OffsetDate.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start))
            offset += rules.Drift * Math.Max(0, (day.Date - start).Days);
        return Math.Round(offset, 3);
    }

    private OffsetRules Rules => new(_settings.OffsetEnabled.Value, _settings.DailyDriftEnabled.Value, _settings.DailyDrift.Value);

    private readonly record struct OffsetRules(bool Enabled, bool DriftEnabled, double Drift);
}
