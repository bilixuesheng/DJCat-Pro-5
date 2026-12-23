using Microsoft.UI.Dispatching;

namespace DJCat.App.Shell;

/// <summary>过一会儿在界面线程上做一件事。没人拿着的 DispatcherQueueTimer 会被回收，就再也不响了，所以在这里留着。</summary>
internal static class Later
{
    private static readonly HashSet<DispatcherQueueTimer> Waiting = [];

    public static void Do(TimeSpan delay, Action action)
    {
        var timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        (timer.Interval, timer.IsRepeating) = (delay, false);
        timer.Tick += (_, _) =>
        {
            Waiting.Remove(timer);
            action();
        };
        Waiting.Add(timer);
        timer.Start();
    }
}
