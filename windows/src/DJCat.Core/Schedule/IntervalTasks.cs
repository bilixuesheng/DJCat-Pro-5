using DJCat.Core.Time;

namespace DJCat.Core.Schedule;

/// <summary>
/// Interval Task 什么时候该做。错过了多少个到点都只补一次，而且只补这条规则开着、没改过期间的：规则一变（包括开关）就从这一刻重新起算。
/// 理由见 docs/adr/0013。
/// </summary>
public sealed class IntervalTasks(TaskList<HomeCardTask> tasks, TaskStates states, Clock clock)
{
    /// <summary>记下的时刻比现在晚这么多，是时钟出过错（主板电池没电、后来又校正），从现在重新起算。</summary>
    private static readonly TimeSpan ClockError = TimeSpan.FromDays(1);

    private IReadOnlyList<HomeCardTask>? _tidied;

    /// <summary>现在该做的；取走就算做过。规则变没变也在这里核对，所以刚改完规则的这一次不会做。</summary>
    public List<HomeCardTask> Take(DateTime now)
    {
        if (!ReferenceEquals(_tidied, tasks.All)) states.Keep((_tidied = tasks.All).Select(t => t.Id));
        List<HomeCardTask> due = [];
        foreach (var task in tasks.All)
        {
            if (task.Trigger != TaskTrigger.Interval) continue;
            var (state, isOn) = (states[task.Id], task.Enabled && tasks.Enabled.Value);
            var rule = $"{task.Interval.Key}|{(isOn ? "on" : "off")}";
            if (state.Rule != rule || state.Since is not { } since || clock.Local(since) - now > ClockError || state.LastDue is { } last && clock.Local(last) - now > ClockError)
            {
                states[task.Id] = state with { Rule = rule, Since = clock.Zoned(now), LastDue = null };
                continue;
            }
            var after = state.LastDue is { } done && done > since ? done : since;
            if (!isOn || task.Interval.Latest(clock.Local(after), now) is not { } point) continue;
            states[task.Id] = state with { LastDue = clock.Zoned(point) };
            due.Add(task);
        }
        return due;
    }
}
