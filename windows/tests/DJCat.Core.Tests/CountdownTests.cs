using DJCat.Core.Time;

namespace DJCat.Core.Tests;

public class CountdownTests
{
    private readonly FakeTime _time = new(new(2026, 10, 23, 0, 0, 0, TimeSpan.Zero));
    private readonly List<CountdownVoice> _voices = [];

    private Countdown Start(int seconds, bool voice = true)
    {
        var countdown = new Countdown(new("数学考试", "请停止答题", seconds, voice), _time);
        countdown.VoiceDue += _voices.Add;
        countdown.Start();
        return countdown;
    }

    private void Pass(Countdown countdown, double seconds)
    {
        _time.Pass(TimeSpan.FromSeconds(seconds));
        countdown.Tick();
    }

    [Fact]
    public void FollowsTheClockNotTheTicks()
    {
        var countdown = Start(3661);
        Assert.Equal("01:01:01", countdown.Text);
        Pass(countdown, 5.2); // 界面卡住了 5 秒
        Assert.Equal((3656, "数学考试"), (countdown.Remaining, countdown.Title));
        Assert.Equal(801, countdown.UntilNextTick!.Value.TotalMilliseconds, 0.01);
        Assert.Equal("100:00:00", Start(360000).Text);
    }

    [Fact]
    public void PausingStopsTheTime()
    {
        var countdown = Start(60);
        _time.Pass(TimeSpan.FromSeconds(5.2));
        countdown.TogglePause();
        Assert.Equal((55, false, null), (countdown.Remaining, countdown.IsRunning, countdown.UntilNextTick));
        Pass(countdown, 100);
        Assert.Equal(55, countdown.Remaining);
        countdown.Adjust(-30);
        Assert.Equal((25, false), (countdown.Remaining, countdown.IsRunning));
        countdown.TogglePause();
        Pass(countdown, 5.1);
        Assert.Equal((20, true), (countdown.Remaining, countdown.IsRunning));
    }

    [Fact]
    public void AdjustingWhileRunningKeepsRunning()
    {
        var countdown = Start(60);
        Pass(countdown, 10);
        countdown.Adjust(10);
        countdown.Adjust(10);
        Assert.Equal((70, true), (countdown.Remaining, countdown.IsRunning));
        countdown.Adjust(-30);
        Assert.Equal(40, countdown.Remaining);
        Pass(countdown, 1);
        Assert.Equal(39, countdown.Remaining);
    }

    [Fact]
    public void EndsWithItsOwnTitleAndCanBeBroughtBack()
    {
        var countdown = Start(20);
        countdown.Adjust(-30);
        Assert.Equal((0, "请停止答题", false, "00:00:00"), (countdown.Remaining, countdown.Title, countdown.IsRunning, countdown.Text));
        countdown.TogglePause();
        countdown.Adjust(-30);
        Assert.True(countdown.HasEnded && !countdown.IsRunning);
        countdown.Adjust(10);
        Assert.Equal((10, "数学考试", true), (countdown.Remaining, countdown.Title, countdown.IsRunning));
        Pass(countdown, 15);
        Assert.Equal([CountdownVoice.End, CountdownVoice.End], _voices);
        countdown.Start();
        Assert.Equal((20, true), (countdown.Remaining, countdown.IsRunning));
    }

    [Fact]
    public void SpeaksOnceAtFifteenMinutesAndOnceAtTheEnd()
    {
        var countdown = Start(910);
        Pass(countdown, 9.5);
        Assert.Empty(_voices);
        Pass(countdown, 1);
        Assert.Equal([CountdownVoice.FifteenMinutes], _voices);
        countdown.Adjust(10);
        countdown.Adjust(10);
        Pass(countdown, 30);
        Assert.Single(_voices); // 倒回去再走过一次不重复
        Pass(countdown, 2000);
        Assert.Equal([CountdownVoice.FifteenMinutes, CountdownVoice.End], _voices);

        _voices.Clear();
        Pass(Start(900), 1); // 一开始就只有 15 分钟
        Pass(Start(910, voice: false), 2000);
        Assert.Empty(_voices);
        Pass(Start(910), 2000); // 睡过了头：只报结束
        Assert.Equal([CountdownVoice.End], _voices);
    }
}
