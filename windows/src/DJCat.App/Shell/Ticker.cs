using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;

namespace DJCat.App.Shell;

/// <summary>
/// 界面线程上的定时器。系统的 DispatcherQueueTimer 和它的回调互相拿着，中间隔着 COM 的引用计数，.NET 的垃圾回收看不穿：
/// 一直连着的话，回调里用到的整页界面就永远放不掉。所以这里只在走着时才连着；走着时它也因此自己留得住，不用有人拿着。
/// </summary>
/// <param name="repeats">一直响到 <see cref="Stop"/>，否则只响一次。</param>
internal sealed class Ticker(Action ring, bool repeats = false)
{
    private DispatcherQueueTimer? _timer;

    public bool IsRunning => _timer is not null;

    /// <summary>过一会儿做一件事。</summary>
    public static void After(TimeSpan delay, Action action) => new Ticker(action).Start(delay);

    /// <summary>等到下一次要画的时候。</summary>
    public static Task NextFrame()
    {
        var done = new TaskCompletionSource();
        void Tick(object? sender, object e)
        {
            CompositionTarget.Rendering -= Tick;
            done.SetResult();
        }
        CompositionTarget.Rendering += Tick;
        return done.Task;
    }

    /// <summary>过 <paramref name="delay"/> 响；正走着就从头算。</summary>
    public void Start(TimeSpan delay)
    {
        Stop();
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        (_timer.Interval, _timer.IsRepeating) = (delay, repeats);
        _timer.Tick += OnTick;
        _timer.Start();
    }

    public void Stop()
    {
        if (_timer is not { } timer) return;
        _timer = null;
        timer.Tick -= OnTick;
        timer.Stop();
    }

    private void OnTick(DispatcherQueueTimer sender, object args)
    {
        if (!repeats) Stop();
        ring();
    }
}
