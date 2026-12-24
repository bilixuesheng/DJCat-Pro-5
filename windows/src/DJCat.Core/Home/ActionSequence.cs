using DJCat.Core.Diagnostics;

namespace DJCat.Core.Home;

public static class ActionSequence
{
    /// <summary>
    /// 从头到尾执行一遍，返回失败的动作和原因。每一步之前都重新取一次最新的动作，所以运行途中改动、删除都算数；
    /// 同一个动作（按 ID）一遍里至多执行一次。
    /// </summary>
    /// <param name="latest">现在的动作；卡片或任务已经没有了就是 null。</param>
    /// <param name="execute">执行一个动作，返回失败的原因。</param>
    public static async Task<IReadOnlyList<string>> Run(Func<IReadOnlyList<HomeAction>?> latest, Func<HomeAction, CancellationToken, Task<string?>> execute, CancellationToken cancel)
    {
        var done = new HashSet<string>();
        List<string> failures = [];
        while (!cancel.IsCancellationRequested && latest()?.FirstOrDefault(a => !done.Contains(a.Id)) is { } action)
        {
            done.Add(action.Id);
            try
            {
                if ((action.Problem() ?? await execute(action, cancel).ConfigureAwait(false)) is { } problem) failures.Add($"{action.Label}：{problem}");
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                failures.Add($"{action.Label}：{e.Reason()}");
            }
        }
        return failures;
    }
}
