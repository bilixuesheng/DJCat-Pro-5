namespace DJCat.Core.Tests;

/// <summary>像界面线程那样一件一件地做：不设的话，进度通知会落在线程池的几个线程上，和测试抢着跑。</summary>
internal sealed class OneAtATime : SynchronizationContext
{
    private readonly Lock _lock = new();
    private Task _last = Task.CompletedTask;

    public override void Post(SendOrPostCallback callback, object? state)
    {
        lock (_lock) _last = _last.ContinueWith(_ =>
        {
            SetSynchronizationContext(this);
            callback(state);
        }, TaskScheduler.Default);
    }
}
