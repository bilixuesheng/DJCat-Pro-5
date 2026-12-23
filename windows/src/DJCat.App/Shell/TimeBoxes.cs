using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Shell;

/// <summary>选时、分、秒的三个下拉框。WinUI 的 TimePicker 选不了秒。</summary>
internal sealed partial class TimeBoxes : StackPanel
{
    private readonly ComboBox _hours = Box(24, "时"), _minutes = Box(60, "分"), _seconds = Box(60, "秒");

    public TimeBoxes()
    {
        (Orientation, Spacing) = (Orientation.Horizontal, 8);
        foreach (var box in (ComboBox[])[_hours, _minutes, _seconds])
        {
            Children.Add(box);
            box.SelectionChanged += (_, _) => Picked?.Invoke();
        }
    }

    /// <summary>选了另一个时间，或者从代码里改了。</summary>
    public event Action? Picked;

    public TimeSpan Time
    {
        get => new(_hours.SelectedIndex, _minutes.SelectedIndex, _seconds.SelectedIndex);
        set => (_hours.SelectedIndex, _minutes.SelectedIndex, _seconds.SelectedIndex) = (value.Hours, value.Minutes, value.Seconds);
    }

    private static ComboBox Box(int count, string unit)
    {
        var box = new ComboBox { MinWidth = 88, ItemsSource = Enumerable.Range(0, count).Select(n => $"{n} {unit}").ToList(), SelectedIndex = 0 };
        AutomationProperties.SetName(box, unit);
        return box;
    }
}
