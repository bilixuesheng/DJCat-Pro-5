using DJCat.Core.Diagnostics;

namespace DJCat.Core.Network;

/// <summary>开机自启时网络常常还没通：没成功就隔一阵再试，越来越疏，之后每 10 分钟一次。</summary>
public static class Retry
{
    private static readonly int[] Waits = [30, 60, 120, 300, 600];

    /// <param name="what">在做什么，写进日志。</param>
    /// <param name="attempt">做一次，做成了是 true。</param>
    public static async Task Until(string what, Func<Task<bool>> attempt, TimeProvider time, CancellationToken cancel)
    {
        for (var tried = 0; !await attempt(); tried++)
        {
            var wait = Waits[Math.Min(tried, Waits.Length - 1)];
            Log.Info($"{what}失败，{wait} 秒后重试");
            await Task.Delay(TimeSpan.FromSeconds(wait), time, cancel);
        }
    }
}
