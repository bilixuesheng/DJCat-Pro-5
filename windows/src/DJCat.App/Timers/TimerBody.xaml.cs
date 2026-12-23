using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace DJCat.App.Timers;

/// <summary>考试倒计时和全屏时钟的正文。两者的标题和时间在同一处、同样大，字号跟着窗口高度走；窗口化时只留时间。</summary>
public sealed partial class TimerBody : UserControl
{
    private readonly bool _windowed;
    private readonly TimeText _time;

    /// <param name="controls">浮在时间下面的按钮。</param>
    internal TimerBody(bool windowed, FrameworkElement? controls = null)
    {
        InitializeComponent();
        _windowed = windowed;
        _time = new TimeText(bold: true, gap: windowed ? 0.17 : 0.27) { HorizontalAlignment = HorizontalAlignment.Center };
        TimeHost.Children.Add(_time);
        Layout.Margin = windowed ? new(16, 12, 16, 56) : new(40, 20, 40, 20); // 窗口化时底下留给操作按钮
        if (windowed) TitleText.Visibility = Visibility.Collapsed;
        if (controls is not null) ControlsHost.Children.Add(controls);
    }

    /// <summary>点了空白处。</summary>
    internal event Action? BlankTapped;

    internal string Title { set => TitleText.Text = value; }

    internal string Time
    {
        set
        {
            var grew = value.Length != _time.Text.Length;
            _time.Text = value;
            if (grew) Fit();
        }
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e) => Fit();

    private void Fit()
    {
        if (ActualHeight == 0 || _time.UnitWidth == 0) return;
        TitleText.FontSize = Math.Max(16, ActualHeight / 14);
        var room = ActualWidth - Layout.Margin.Left - Layout.Margin.Right;
        _time.Size = Math.Max(32, Math.Min(ActualHeight * 9 / (_windowed ? 20 : 40), room / _time.UnitWidth));
    }

    private void OnBlankTapped(object sender, TappedRoutedEventArgs e) => BlankTapped?.Invoke();
}
