namespace DJCat.Core.Tests;

/// <summary>假的系统时间和计数器，各走各的；等在它上面的定时器由 <see cref="Pass"/> 叫醒。时区固定是东八区。</summary>
internal sealed class FakeTime(DateTimeOffset start) : TimeProvider
{
    private readonly List<Timer> _timers = [];
    private long _counter = 5_000_000;

    public DateTimeOffset Utc { get; set; } = start;
    /// <summary>接下来每次读计数器得到的秒数，用完了才读真正的计数器。</summary>
    public Queue<double> Readings { get; } = [];

    public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.CreateCustomTimeZone("UTC+8", TimeSpan.FromHours(8), null, null);
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => Readings.TryDequeue(out var seconds) ? TimeSpan.FromSeconds(seconds).Ticks : _counter;
    public override DateTimeOffset GetUtcNow() => Utc;

    /// <summary>有几个定时器还等着。</summary>
    public int Waiting => _timers.Count(timer => timer.IsWaiting);

    /// <summary>一下子过了这么久：到点的定时器各响一次，像睡醒时那样。</summary>
    public void Pass(TimeSpan time)
    {
        Utc += time;
        _counter += time.Ticks;
        foreach (var timer in _timers.ToList()) timer.Check(_counter);
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new Timer(this, () => callback(state));
        timer.Change(dueTime, period);
        _timers.Add(timer);
        return timer;
    }

    private sealed class Timer(FakeTime time, Action fire) : ITimer
    {
        private long? _due;
        private TimeSpan _period;

        public bool IsWaiting => _due is not null;

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            _due = dueTime < TimeSpan.Zero ? null : time._counter + dueTime.Ticks;
            _period = period;
            return true;
        }

        public void Check(long now)
        {
            if (!(now >= _due)) return;
            _due = _period > TimeSpan.Zero ? now + _period.Ticks : null;
            fire();
        }

        public void Dispose() => time._timers.Remove(this);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return default;
        }
    }
}
