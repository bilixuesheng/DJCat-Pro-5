using System.Globalization;
using DJCat.Core.Diagnostics;
using DJCat.Core.Settings;

namespace DJCat.Core.Time;

/// <param name="SyncedAt">上次成功时的 Calibrated Time。</param>
/// <param name="Deviation">那次测出的系统时钟比标准时间慢多少，负数是快。</param>
/// <param name="Error">最近一次失败的原因，之后成功了就清空。</param>
public sealed record TimeSyncState(bool Syncing = false, DateTime? SyncedAt = null, TimeSpan Deviation = default, string Error = "")
{
    /// <summary>给人看的一句话。</summary>
    public string Describe(DateTime now)
    {
        if (Syncing) return "正在同步…";
        if (SyncedAt is not { } at) return Error.Length > 0 ? $"同步失败：{Error}，正在使用系统时间" : "未同步，正在使用系统时间";
        var when = at.ToString(at.Date == now.Date ? "HH:mm:ss" : "M月d日 HH:mm", CultureInfo.InvariantCulture);
        if (Error.Length > 0) return $"同步失败：{Error}，继续使用 {when} 校准的时间";
        var seconds = Math.Abs(Deviation.TotalSeconds).ToString("0.###", CultureInfo.InvariantCulture);
        return $"上次同步 {when}，本机时钟{(seconds == "0" ? "是准的" : $"{(Deviation > TimeSpan.Zero ? "慢" : "快")} {seconds} 秒")}";
    }
}

/// <summary>
/// Time Sync：启动时、每小时、换了时间服务器、用户要求，以及发现有人改了 Windows 时间或电脑睡过一觉时，各校准一次。
/// 失败时接着用上次成功的结果；结果不存盘。只在界面线程上用。
/// </summary>
/// <param name="ask">向这个服务器问标准时间。</param>
public sealed class TimeSync(TimeSettings settings, Clock clock, TimeProvider system, Func<string, Task<NtpAnswer>> ask)
{
    private static readonly TimeSpan Period = TimeSpan.FromHours(1);
    private static readonly TimeSpan WatchPeriod = TimeSpan.FromSeconds(5);
    /// <summary>系统时钟和计数器走的差了这么多，就是有人改了时间。</summary>
    private static readonly TimeSpan ClockChange = TimeSpan.FromSeconds(1);
    /// <summary>两次检查之间过了这么久，就是睡过一觉。</summary>
    private static readonly TimeSpan SleepGap = TimeSpan.FromMinutes(1);
    /// <summary>自定义服务器边打字边存，停手这么久才去问。</summary>
    private static readonly TimeSpan TypingPause = TimeSpan.FromSeconds(1);

    private readonly PeriodicTimer _watch = new(WatchPeriod, system);
    private bool _stopped;
    private bool _running;
    private bool _wanted;
    private int _edits;

    public TimeSyncState State { get; private set; } = new();
    public event Action? StateChanged;

    public void Start()
    {
        settings.SyncEnabled.Changed += on =>
        {
            if (on)
            {
                Sync();
                return;
            }
            clock.Forget();
            Become(new());
        };
        settings.Server.Changed += _ => SyncAfterTyping();
        settings.CustomServer.Changed += _ => SyncAfterTyping();
        Watch();
        Sync();
    }

    public void Stop()
    {
        _stopped = true;
        _watch.Dispose();
    }

    /// <summary>现在就校准一次；正在校准时，完了再来一次。</summary>
    public async void Sync()
    {
        _wanted = true;
        if (_running) return;
        _running = true;
        while (_wanted && IsOn)
        {
            _wanted = false;
            Become(State with { Syncing = true });
            NtpAnswer? answer = null;
            var error = "";
            try { answer = await ask(Host); }
            catch (NtpException e)
            {
                Log.Warn($"网络校时失败：{e.Message}");
                error = e.Message;
            }
            catch (Exception e)
            {
                Log.Error("网络校时出错", e);
                error = $"同步出错：{e.Reason()}";
            }
            if (!IsOn) break; // 问的时候关掉了，状态已经清空
            if (answer is null)
            {
                Become(State with { Syncing = false, Error = error });
                continue;
            }
            clock.Calibrate(answer.Time, answer.Timestamp);
            var deviation = clock.Deviation!.Value;
            Log.Info($"网络校时：标准时间比系统时间快 {deviation.TotalSeconds:+0.000;-0.000} 秒，往返 {answer.RoundTrip.TotalMilliseconds:0} ms");
            Become(new(SyncedAt: clock.Now, Deviation: deviation));
        }
        _running = false;
    }

    private bool IsOn => !_stopped && settings.SyncEnabled.Value;

    private string Host => settings.Server.Value switch
    {
        TimeServer.Tencent => "ntp.tencent.com",
        TimeServer.NationalTimeService => "ntp.ntsc.ac.cn",
        TimeServer.Microsoft => "time.windows.com",
        TimeServer.Custom => settings.CustomServer.Value.Trim(),
        _ => "ntp.aliyun.com",
    };

    private void Become(TimeSyncState state)
    {
        State = state;
        StateChanged?.Invoke();
    }

    private async void SyncAfterTyping()
    {
        var edit = ++_edits;
        await Task.Delay(TypingPause, system);
        if (edit == _edits) Sync();
    }

    private async void Watch()
    {
        var (time, timestamp, period) = (system.GetUtcNow(), system.GetTimestamp(), system.GetTimestamp());
        while (await _watch.WaitForNextTickAsync())
        {
            var passed = system.GetElapsedTime(timestamp);
            var jumped = (system.GetUtcNow() - time - passed).Duration() > ClockChange || passed > SleepGap;
            (time, timestamp) = (system.GetUtcNow(), system.GetTimestamp());
            var due = system.GetElapsedTime(period) >= Period;
            if (due) period = timestamp;
            if (jumped || due) Sync();
        }
    }
}
