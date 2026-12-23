using DJCat.Core.Diagnostics;

namespace DJCat.Core.Schedule;

/// <summary>播报一条接一条地放，同时到点的排队。在界面线程上用。</summary>
/// <param name="play">放完一条才结束；放不了就抛异常，说明可以直接给人看。</param>
public sealed class BroadcastQueue(Func<BroadcastTask, CancellationToken, Task> play)
{
    private readonly CancellationTokenSource _stop = new();
    private Task _last = Task.CompletedTask;
    private int _left;

    /// <summary>这一条没放成，和原因。</summary>
    public event Action<BroadcastTask, Exception>? Failed;

    /// <summary>排着的都放完了。</summary>
    public event Action? Finished;

    /// <summary>排到最后；放完（或没放成）才结束，不抛异常。</summary>
    public Task Add(BroadcastTask task)
    {
        _left++;
        return _last = PlayAfter(_last, task);
    }

    private async Task PlayAfter(Task before, BroadcastTask task)
    {
        await before;
        if (_stop.IsCancellationRequested) return;
        Log.Info($"播报“{task.Name}”");
        try
        {
            await play(task, _stop.Token);
            Log.Info($"播报“{task.Name}”放完了");
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { return; }
        catch (Exception e)
        {
            Log.Warn($"播报“{task.Name}”失败", e);
            Failed?.Invoke(task, e);
        }
        if (--_left == 0) Finished?.Invoke();
    }

    /// <summary>马上停下，排着的也不放了；退出时用。</summary>
    public void Stop() => _stop.Cancel();
}
