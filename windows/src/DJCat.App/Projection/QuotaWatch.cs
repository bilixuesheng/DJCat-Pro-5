using DJCat.Core.AI;
using Microsoft.UI.Dispatching;

namespace DJCat.App.Projection;

/// <summary>盯着 Daily Quota：用得着时每 30 秒问一次，跟上 0 点刷新、双倍时段起止和管理员改额度。</summary>
internal sealed class QuotaWatch
{
    private readonly Action _changed;
    private readonly DispatcherQueueTimer _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
    private bool _asking;
    private int _learned;

    /// <param name="isWanted">每次要问之前看看还用不用得着；用不着了就停下，等下次 <see cref="Start"/>。</param>
    /// <param name="changed">额度可能变了。</param>
    public QuotaWatch(Func<bool> isWanted, Action changed)
    {
        _changed = changed;
        _timer.Interval = TimeSpan.FromSeconds(30);
        _timer.Tick += (_, _) =>
        {
            if (isWanted()) Ask();
            else _timer.Stop();
        };
    }

    /// <summary>还没问到、问不到都是 null。</summary>
    public Quota? Quota { get; private set; }

    /// <summary>知道，而且不够整理一次。不知道时不算不够，交给服务端判断。</summary>
    public bool IsShort => Quota is { IsEnough: false };

    /// <summary>给人看的剩余点数。</summary>
    public string Remaining => Quota is { } quota ? $"{quota.Remaining}" : _asking ? "正在查询" : "暂时无法获取";

    /// <summary>要用了：马上问一次，之后一直盯着。已经盯着时什么都不做。</summary>
    public void Start()
    {
        if (_timer.IsRunning) return;
        _timer.Start();
        Ask();
    }

    public void Stop() => _timer.Stop();

    public async void Ask()
    {
        if (_asking) return;
        _asking = true;
        var before = _learned;
        var quota = await App.Services.AI.AskQuota();
        _asking = false;
        if (before == _learned) Quota = quota; // 问的途中整理完了的话，那边带回来的更新
        _changed();
    }

    /// <summary>整理的回应里带着剩余点数。</summary>
    public void Learn(Conversion conversion)
    {
        _learned++;
        Quota = conversion.Remaining is { } remaining ? new(remaining, Quota?.Limit ?? remaining, conversion.Cost, Quota?.HasPeak ?? false) : null;
        _changed();
    }
}
