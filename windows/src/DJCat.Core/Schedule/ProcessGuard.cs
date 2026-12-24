using DJCat.Core.Diagnostics;

namespace DJCat.Core.Schedule;

/// <summary>守护停了的原因：<paramref name="Label"/> 写在卡片上，<paramref name="Message"/> 在提示里说清楚。</summary>
public sealed record GuardStop(string Label, string Message)
{
    public static readonly GuardStop RepeatedExit = new("反复退出", "程序打开后反复退出，已停止守护。选中的可能是启动器，请改选它打开的主程序。");
    public static readonly GuardStop Missing = new("文件不存在", "程序文件不存在，已停止守护。");
    public static readonly GuardStop NeedsElevation = new("需要管理员权限", "程序需要管理员权限，电教猫无法打开它，已停止守护。");
    public static GuardStop Unstartable(string reason) => new("无法启动", $"无法打开程序（{reason}），已停止守护。");
}

/// <summary>看哪些程序开着、打开程序。都在后台线程里调用。</summary>
public interface IGuardHost
{
    /// <summary>当前登录会话里开着的程序，每个都是 <see cref="Identify"/> 给的样子；列不出来是 null。</summary>
    IReadOnlySet<string>? Running();

    /// <summary>同一个可执行文件的不同写法对应同一个。</summary>
    string Identify(string program);

    /// <summary>打开程序，返回打不开的原因。不弹 UAC：讲台上一遍遍弹出来，学生点“否”照样失败。</summary>
    GuardStop? Launch(GuardedProgram program);
}

/// <summary>
/// Process Guard：电教猫开着的时候，被守护的程序一不在就重新打开。规则与 Pro 5 相同（docs/adr/0011）：
/// 连着两次没看见才算不在，放过程序自己重启的空档；打开后撑不过半分钟、连着六次就放弃。
/// </summary>
/// <param name="isBusy">这个程序现在不能碰，比如正在搬它所在的文件夹。</param>
public sealed class ProcessGuard(IGuardHost host, TimeProvider time, Func<GuardedProgram, bool> isBusy)
{
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(3), QuickExit = TimeSpan.FromSeconds(30);
    /// <summary>开机静默启动以后先只看着：被守护的程序可能也在自启，教室电脑的机械硬盘启动慢。</summary>
    public static readonly TimeSpan StartupHold = TimeSpan.FromSeconds(60);
    private const int MostQuickExits = 6;

    private sealed class Watched(string id, GuardedProgram program)
    {
        public string Id => id;
        public GuardedProgram Program => program;
        public string? Key;
        public bool Missed;
        public TimeSpan MissedAt;
        public TimeSpan? LaunchedAt;
        public int QuickExits;
        public GuardStop? Stop;
    }

    private readonly Lock _lock = new();
    private readonly Lock _launching = new(); // 从最后确认到程序打开都拿着；Shutdown 等它放开，叫停以后就不会再有程序被打开
    private readonly CancellationTokenSource _halt = new();
    private readonly long _origin = time.GetTimestamp();
    private List<Watched> _watched = [];
    private List<Watched> _parked = []; // 关掉的规则，只留着停了的原因，重新打开时从头来
    private TimeSpan _hold;

    private TimeSpan Now => time.GetElapsedTime(_origin);

    /// <summary>有一条停了；在后台线程里说。</summary>
    public event Action<string, GuardStop>? Stopped;

    /// <summary>换上要守护的规则。没变的接着看；刚打开的、换了程序或参数的从头开始。</summary>
    public void Follow(IReadOnlyList<HomeCardTask> tasks, bool enabled)
    {
        var rules = tasks.Where(t => t.Trigger == TaskTrigger.Guard && t.Program.Path.Length > 0).ToList();
        lock (_lock)
        {
            if (_halt.IsCancellationRequested) return;
            var known = _parked.Concat(_watched).ToList();
            _watched = [.. rules.Where(t => enabled && t.Enabled).DistinctBy(t => WindowsPath.Key(t.Program.FullPath)).Select(t => _watched.Find(w => w.Id == t.Id && w.Program == t.Program) ?? new(t.Id, t.Program))];
            _parked = [.. known.Where(w => w.Stop is not null && _watched.TrueForAll(o => o.Id != w.Id) && rules.Exists(t => t.Id == w.Id && t.Program == w.Program)).DistinctBy(w => w.Id)];
        }
    }

    /// <summary>接下来这么久只看不打开；期间程序自己起来了就什么都不做。</summary>
    public void Hold(TimeSpan duration) => _hold = Now + duration;

    /// <summary>这一条停了没有，为什么。</summary>
    public GuardStop? StopOf(string id)
    {
        lock (_lock) return (_watched.Find(w => w.Id == id) ?? _parked.Find(w => w.Id == id))?.Stop;
    }

    /// <summary>开始在后台看着。</summary>
    public void Start() => Task.Run(async () =>
    {
        while (!_halt.IsCancellationRequested)
        {
            try { Check(); }
            catch (Exception e) { Log.Error("进程守护检查失败", e); }
            try { await Task.Delay(Every, time, _halt.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    });

    /// <summary>不再守护任何程序：要退出、关机或注销了。返回以后不会再有程序被打开。</summary>
    public void Shutdown()
    {
        lock (_lock)
        {
            _halt.Cancel();
            (_watched, _parked) = ([], []);
        }
        lock (_launching) { }
    }

    /// <summary>看一次。</summary>
    internal void Check()
    {
        Watched[] watched;
        lock (_lock) watched = [.. _watched.Where(w => w.Stop is null)];
        if (watched.Length == 0 || host.Running() is not { } running) return; // 列不出来时什么都不知道，不能当成都没开
        var now = Now;
        foreach (var w in watched)
        {
            if (running.Contains(w.Key ??= host.Identify(w.Program.FullPath)))
            {
                w.Missed = false;
                if (now - w.LaunchedAt >= QuickExit) (w.LaunchedAt, w.QuickExits) = (null, 0);
                continue;
            }
            if (!w.Missed)
            {
                (w.Missed, w.MissedAt) = (true, now);
                continue;
            }
            if (w.LaunchedAt is { } launched)
            {
                w.QuickExits = w.MissedAt - launched < QuickExit ? w.QuickExits + 1 : 0;
                w.LaunchedAt = null;
                if (w.QuickExits >= MostQuickExits)
                {
                    Give(w, GuardStop.RepeatedExit);
                    continue;
                }
            }
            if (now < _hold || isBusy(w.Program)) continue;
            GuardStop? problem;
            lock (_launching)
            {
                lock (_lock)
                    if (!_watched.Contains(w)) continue;
                Log.Info($"进程守护打开 {w.Program.Path}");
                problem = host.Launch(w.Program);
            }
            if (problem is not null) Give(w, problem);
            else (w.LaunchedAt, w.Missed) = (now, false);
        }
    }

    private void Give(Watched w, GuardStop reason)
    {
        lock (_lock)
        {
            if (!_watched.Contains(w)) return; // 途中关掉了或者换了程序，不替旧规则说停
            w.Stop = reason;
        }
        Log.Warn($"进程守护停止 {w.Program.Path}：{reason.Label}");
        Stopped?.Invoke(w.Id, reason);
    }
}
