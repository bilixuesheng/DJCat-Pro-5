using DJCat.Core.Diagnostics;
using DJCat.Core.Time;

namespace DJCat.Core.Schedule;

/// <summary>
/// 到点就把任务交出去做，一直在，不管主窗口开没开过。每类任务按自己的时间（<see cref="Clock.ScheduledTaskTime"/>）匹配；
/// 界面短暂卡住错过的补上，睡了一觉错过的不补；时间往回跳（校时、改偏移、零点的每日漂移）时同一次不重复。
/// </summary>
public sealed class Scheduler(Clock clock, TimeProvider time)
{
    /// <summary>错过多久以内的还补：播报和自动任务一分钟，关机五秒。</summary>
    public static readonly TimeSpan CatchUp = TimeSpan.FromSeconds(60), ShutdownCatchUp = TimeSpan.FromSeconds(5);

    private readonly List<(ScheduledTaskKind Kind, Action<DateTime> Check)> _kinds = [];

    public void Add<T>(ScheduledTaskKind kind, TaskList<T> list, TimeSpan catchUp, Action<T> run) where T : ScheduledTask
    {
        var due = new DueTasks<T>(catchUp);
        Add(kind, now => due.Take(list.Enabled.Value ? list.All : [], now), run);
    }

    /// <summary>另有一套到点规则的任务。</summary>
    /// <param name="take">现在该做的，每秒问一次；取走就算做过。</param>
    public void Add<T>(ScheduledTaskKind kind, Func<DateTime, IReadOnlyList<T>> take, Action<T> run) where T : ScheduledTask => _kinds.Add((kind, now =>
    {
        foreach (var task in take(now))
        {
            Log.Info($"{kind.Name}“{task.Name}”到点");
            try { run(task); }
            catch (Exception e) { Log.Error($"{kind.Name}“{task.Name}”出错", e); } // 一条出错，后面的照样到点
        }
    }));

    /// <summary>每到一个整秒看一次，直到取消。在界面线程上叫。</summary>
    public async Task Run(CancellationToken cancel)
    {
        while (!cancel.IsCancellationRequested)
        {
            Check();
            var now = clock.Now;
            try { await Task.Delay(Clock.UntilNextSecond([.. _kinds.Select(k => clock.ScheduledTaskTime(k.Kind, now))]), time, cancel); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>看一次。</summary>
    public void Check()
    {
        var now = clock.Now;
        foreach (var (kind, check) in _kinds) check(clock.ScheduledTaskTime(kind, now));
    }
}

/// <summary>一类任务里，从上次看到现在之间到点的那些。</summary>
internal sealed class DueTasks<T>(TimeSpan catchUp) where T : ScheduledTask
{
    private static readonly TimeSpan OneSecond = TimeSpan.FromSeconds(1), Remembered = TimeSpan.FromDays(1);
    private readonly HashSet<(DateTime At, object Task, int Nth)> _done = [];
    private DateTime? _last;

    /// <summary>时间往前走了就补上中间的；第一次看、往回跳了、或者隔了一分钟以上（电脑睡过），只看刚过去的这一秒。</summary>
    public List<T> Take(IReadOnlyList<T> tasks, DateTime now)
    {
        var from = _last is { } last && last < now && now - last <= Scheduler.CatchUp ? last : now - OneSecond;
        _last = now;
        if (from < now - catchUp) from = now - catchUp;
        List<T> due = [];
        for (var day = from.Date; day <= now.Date; day = day.AddDays(1))
        {
            var seen = new Dictionary<object, int>();
            foreach (var task in tasks)
            {
                var nth = seen[task.Identity] = seen.GetValueOrDefault(task.Identity) + 1;
                var at = day + task.Time;
                if (task.IsOn(day) && at > from && at <= now && _done.Add((at, task.Identity, nth))) due.Add(task);
            }
        }
        _done.RemoveWhere(d => d.At < now - Remembered);
        return due;
    }
}
