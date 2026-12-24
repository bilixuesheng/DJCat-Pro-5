using DJCat.App.Shell;
using DJCat.Core.Settings;
using DJCat.Core.Time;

namespace DJCat.App.Timers;

/// <summary>Fullscreen Clock：显示 Calibrated Time，从不加 Time Offset，给学生看的是标准时间。</summary>
internal sealed partial class ClockWindow : TimerWindow
{
    private readonly Clock _clock;

    public ClockWindow(Clock clock, AppSettings settings, Theme theme) : base("全屏时钟", settings.Clock, settings.Personalization, theme)
    {
        _clock = clock;
        Tick();
    }

    protected override string CloseWarning => "关闭当前的全屏时钟？";

    protected override TimerBody CreateBody(bool windowed) => new(windowed) { Title = "当前时间" };

    protected override void Refresh(TimerBody body) => body.Time = _clock.Now.ToString("HH:mm:ss");

    protected override void Tick()
    {
        Refresh();
        TickIn(Clock.UntilNextSecond(_clock.Now));
    }
}
