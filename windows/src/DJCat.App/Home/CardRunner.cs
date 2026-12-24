using DJCat.Core.Home;
using DJCat.Platform;

namespace DJCat.App.Home;

/// <summary>在后台执行 Custom Home Card。</summary>
internal sealed class CardRunner(HomeBoard board)
{
    private readonly List<(string Id, CancellationTokenSource Cancel, Task Work)> _running = [];

    /// <summary>执行完了，但有动作失败。</summary>
    public event Action<IReadOnlyList<string>>? Failed;

    public bool IsRunning(string id) => _running.Exists(r => r.Id == id);

    /// <summary>跑一遍，做完才返回。</summary>
    public async Task Start(string id)
    {
        var cancel = new CancellationTokenSource();
        var work = Task.Run(() => ActionSequence.Run(() => board.CustomCards.FirstOrDefault(c => c.Id == id)?.Actions, ActionRunner.Run, cancel.Token));
        var run = (id, cancel, (Task)work);
        _running.Add(run);
        var failures = await work;
        _running.Remove(run);
        if (failures.Count > 0 && !cancel.IsCancellationRequested) Failed?.Invoke(failures);
        cancel.Dispose();
    }

    public void Cancel(string id)
    {
        foreach (var run in _running.Where(r => r.Id == id)) run.Cancel.Cancel();
    }

    /// <summary>退出时：全部停下，最多等一秒。</summary>
    public void Shutdown()
    {
        foreach (var run in _running) run.Cancel.Cancel();
        Task.WaitAll([.. _running.Select(r => r.Work)], 1000);
    }
}
