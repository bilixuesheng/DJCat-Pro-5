namespace DJCat.Core.Time;

/// <summary>一场考试倒计时怎么走。</summary>
/// <param name="EndTitle">到时间后换上的标题。</param>
/// <param name="Voice">剩 15 分钟和结束时要不要出声。</param>
public sealed record CountdownPlan(string Title, string EndTitle, int Seconds, bool Voice)
{
    public const string DefaultTitle = "距离考试结束还剩", DefaultEndTitle = "考试结束";
}

public enum CountdownVoice { FifteenMinutes, End }

/// <summary>
/// Exam Countdown 的走时。跟着计数器走，不数定时器响了几次：界面卡住或电脑睡过一觉，醒来还是对的。
/// 自己不带定时器，由窗口按 <see cref="UntilNextTick"/> 来叫 <see cref="Tick"/>。
/// </summary>
public sealed class Countdown(CountdownPlan plan, TimeProvider time)
{
    private const int ReminderSeconds = 15 * 60;

    private TimeSpan _left = TimeSpan.FromSeconds(plan.Seconds); // 走着的时候是 _since 那一刻剩的
    private long? _since;
    private bool _reminded;

    public int Remaining { get; private set; } = plan.Seconds;
    public bool IsRunning => _since is not null;
    public bool HasEnded => Remaining == 0;
    public string Title => HasEnded ? plan.EndTitle : plan.Title;
    public string Text => $"{Remaining / 3600:00}:{Remaining / 60 % 60:00}:{Remaining % 60:00}";

    /// <summary>显示的秒数下一次该变还要多久；没在走就是空的。</summary>
    public TimeSpan? UntilNextTick => IsRunning ? Left - TimeSpan.FromSeconds(Remaining - 1) + TimeSpan.FromMilliseconds(1) : null;

    public event Action? Changed;
    public event Action<CountdownVoice>? VoiceDue;

    /// <summary>从头开始走；重置也是它。</summary>
    public void Start()
    {
        (_left, _since, _reminded) = (TimeSpan.FromSeconds(plan.Seconds), time.GetTimestamp(), false);
        Remaining = plan.Seconds;
        Changed?.Invoke();
    }

    public void Tick() => Show(Left);

    /// <summary>暂停或继续。结束以后不起作用。</summary>
    public void TogglePause()
    {
        Tick();
        if (HasEnded) return;
        (_left, _since) = (Left, IsRunning ? null : time.GetTimestamp());
        Changed?.Invoke();
    }

    /// <summary>剩的时间加减几秒。结束以后加回来就接着走，标题也换回来。</summary>
    public void Adjust(int seconds)
    {
        if (HasEnded) (_left, _since) = (TimeSpan.Zero, time.GetTimestamp());
        _left += TimeSpan.FromSeconds(seconds);
        Tick();
    }

    private TimeSpan Left => _since is { } since ? _left - time.GetElapsedTime(since) : _left;

    private void Show(TimeSpan left)
    {
        var before = Remaining;
        Remaining = Math.Max(0, (int)Math.Ceiling(left.TotalSeconds));
        if (HasEnded) (_left, _since) = (TimeSpan.Zero, null);
        Changed?.Invoke();
        if (!plan.Voice) return;
        if (!_reminded && before > ReminderSeconds && Remaining is > 0 and <= ReminderSeconds)
        {
            _reminded = true;
            VoiceDue?.Invoke(CountdownVoice.FifteenMinutes);
        }
        if (before > 0 && HasEnded) VoiceDue?.Invoke(CountdownVoice.End);
    }
}
