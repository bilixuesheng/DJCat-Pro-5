using DJCat.App.Display;
using DJCat.App.Shell;
using DJCat.Core.Home;
using DJCat.Core.Settings;
using DJCat.Core.Time;
using DJCat.Platform;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Timers;

/// <summary>Exam Countdown。全屏时点一下空白处，时间下面出现倒回、暂停和快进，十秒不碰就收起。</summary>
internal sealed partial class CountdownWindow : TimerWindow
{
    private readonly CountdownSettings _settings;
    private readonly Countdown _countdown;
    private readonly DispatcherQueueTimer _hide;
    private StackPanel? _controls; // 只有全屏时有
    private FontIcon? _pauseIcon;

    public CountdownWindow(CountdownPlan plan, AppSettings settings, Theme theme) : base("考试倒计时", settings.Countdown, settings.Personalization, theme)
    {
        _settings = settings.Countdown;
        _hide = DispatcherQueue.CreateTimer();
        (_hide.Interval, _hide.IsRepeating) = (TimeSpan.FromSeconds(10), false);
        _hide.Tick += (_, _) => ShowControls(false);
        _countdown = new Countdown(plan, TimeProvider.System);
        _countdown.Changed += () =>
        {
            Refresh();
            TickIn(_countdown.UntilNextTick);
        };
        _countdown.VoiceDue += voice => Sound.Play(Path.Combine(AppContext.BaseDirectory, "Assets", "Sounds", voice == CountdownVoice.End ? "end.wav" : "15.wav"));
        Closed += (_, _) =>
        {
            _hide.Stop();
            Sound.Stop();
        };
        _countdown.Start();
    }

    protected override string CloseWarning => "关闭后不会保存倒计时进度。";

    protected override TimerBody CreateBody(bool windowed)
    {
        _hide.Stop();
        _controls = windowed ? null : CreateControls();
        var body = new TimerBody(windowed, _controls);
        body.BlankTapped += () => ShowControls(_controls is { IsHitTestVisible: false });
        return body;
    }

    protected override void Refresh(TimerBody body)
    {
        (body.Title, body.Time) = (_countdown.Title, _countdown.Text);
        _pauseIcon?.Glyph = IconLibrary.Glyph(_countdown.IsRunning || _countdown.HasEnded ? "PAUSE" : "PLAY");
    }

    protected override void Tick() => _countdown.Tick();

    protected override void AddButtons(DisplayFace face)
    {
        Button reset = null!;
        reset = face.AddButton("\uE72C", "重置", () =>
        {
            if (_settings.ConfirmBeforeReset.Value) Confirm(reset, "确认重置？", "倒计时将恢复到最初设置的时间。", "重置", _countdown.Start);
            else _countdown.Start();
        });
    }

    private StackPanel CreateControls()
    {
        _pauseIcon = LibraryIcon("PAUSE");
        return new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 16, Opacity = 0, IsHitTestVisible = false,
            OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(200) },
            Children =
            {
                Round(LibraryIcon("SKIP_BACK"), "倒回10秒", "DefaultButtonStyle", () => _countdown.Adjust(10)),
                Round(_pauseIcon, "暂停或继续", "AccentButtonStyle", _countdown.TogglePause),
                Round(LibraryIcon("SKIP_FORWARD"), "快进30秒", "DefaultButtonStyle", () => _countdown.Adjust(-30)),
            },
        };

        Button Round(FontIcon icon, string name, string style, Action act)
        {
            var button = new Button { Width = 56, Height = 56, IsTabStop = false, Padding = new(0), CornerRadius = new(28), Content = icon, Style = (Style)Application.Current.Resources[style] };
            AutomationProperties.SetName(button, name);
            ToolTipService.SetToolTip(button, name);
            button.Click += (_, _) =>
            {
                act();
                _hide.Stop();
                _hide.Start(); // 还在用，重新数十秒
            };
            return button;
        }
    }

    private void ShowControls(bool shown)
    {
        _hide.Stop();
        if (_controls is null) return;
        (_controls.IsHitTestVisible, _controls.Opacity) = (shown, shown ? 1 : 0);
        if (shown) _hide.Start();
    }

    private static FontIcon LibraryIcon(string name) => new() { Style = (Style)Application.Current.Resources["LibraryIconStyle"], Glyph = IconLibrary.Glyph(name), FontSize = 24 };
}
