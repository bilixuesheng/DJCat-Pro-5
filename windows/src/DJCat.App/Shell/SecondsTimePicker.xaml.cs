using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Foundation;

namespace DJCat.App.Shell;

/// <summary>选时、分、秒。样子和用法照系统的时间选择器，它自己只能选到分。</summary>
public sealed partial class SecondsTimePicker : UserControl
{
    private readonly string _name;
    private TimeSpan _time;

    /// <param name="name">选的是什么时间，读屏软件会念。</param>
    internal SecondsTimePicker(string name)
    {
        InitializeComponent();
        _name = name;
        Time = default;
    }

    /// <summary>用户选了另一个时间。</summary>
    internal event Action? Picked;

    /// <summary>一天以内，精确到秒。</summary>
    internal TimeSpan Time
    {
        get => _time;
        set
        {
            _time = value;
            (HoursText.Text, MinutesText.Text, SecondsText.Text) = ($"{value.Hours}时", $"{value.Minutes}分", $"{value.Seconds}秒");
            AutomationProperties.SetName(TimeButton, $"{_name}：{HoursText.Text}{MinutesText.Text}{SecondsText.Text}");
        }
    }

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        var wheels = new TimeWheels(_time);
        var flyout = new Flyout { Content = wheels, FlyoutPresenterStyle = (Style)Resources["WheelsPresenterStyle"], ShouldConstrainToRootBounds = false };
        wheels.Answered += time =>
        {
            flyout.Hide();
            if (time is not { } picked || picked == _time) return;
            Time = picked;
            Picked?.Invoke();
        };
        flyout.ShowAt(TimeButton, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft, Position = new(0, Top()) });
    }

    /// <summary>弹出层的顶边相对按钮的位置：选中的那一行正好盖住按钮，屏幕上下放不下就挪进来。</summary>
    private double Top()
    {
        const double border = 1;
        var top = TimeButton.ActualHeight / 2 - TimeWheels.Middle - border;
        var at = XamlRoot.CoordinateConverter.ConvertLocalToScreen(TimeButton.TransformToVisual(null).TransformPoint(default));
        var area = DisplayArea.GetFromPoint(at, DisplayAreaFallback.Nearest).WorkArea;
        double above = (area.Y - at.Y) / XamlRoot.RasterizationScale, below = (area.Y + area.Height - at.Y) / XamlRoot.RasterizationScale - TimeWheels.FullHeight - 2 * border;
        return Math.Max(above, Math.Min(top, below));
    }
}
