using DJCat.App.Display;
using DJCat.App.Shell;
using DJCat.Core.Display;
using DJCat.Core.Settings;
using Microsoft.UI.Xaml;

namespace DJCat.App.Timers;

/// <summary>考试倒计时和全屏时钟共用的窗口：没选背景时黑底，窗口化是固定大小的一条。</summary>
internal abstract partial class TimerWindow : DisplayWindow
{
    private readonly Ticker _timer;

    protected TimerWindow(string title, DisplaySettings display, PersonalizationSettings personalization, Theme theme) : base(title, display, personalization, theme)
    {
        _timer = new(Tick);
        Closed += (_, _) => _timer.Stop();
    }

    protected override bool AlwaysBlack => true;

    protected override Box InitialWindowedBox(Box work) => CardLayout.WindowedTimer(work);

    protected override FrameworkElement CreateBody(bool windowed, FrameworkElement? previous)
    {
        var body = CreateBody(windowed);
        Refresh(body);
        return body;
    }

    protected abstract TimerBody CreateBody(bool windowed);

    /// <summary>把现在的标题和时间写上去。</summary>
    protected abstract void Refresh(TimerBody body);

    /// <summary>约好的时刻到了。</summary>
    protected abstract void Tick();

    protected void Refresh()
    {
        if (CurrentBody is TimerBody body) Refresh(body);
    }

    /// <summary>过这么久叫一次 <see cref="Tick"/>；空的就是不用再叫。</summary>
    protected void TickIn(TimeSpan? wait)
    {
        if (wait is { } time) _timer.Start(time);
        else _timer.Stop();
    }
}
