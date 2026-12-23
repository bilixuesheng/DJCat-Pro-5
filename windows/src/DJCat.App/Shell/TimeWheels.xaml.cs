using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace DJCat.App.Shell;

/// <summary><see cref="SecondsTimePicker"/> 弹出来的三列。</summary>
public sealed partial class TimeWheels : UserControl
{
    /// <summary>选中的那一行的中线离顶上多远，和一共多高；都不算弹出层的边框。</summary>
    internal const double Middle = 177, FullHeight = 395;

    internal TimeWheels(TimeSpan time)
    {
        InitializeComponent();
        Hours.Fill("时", 24, time.Hours);
        Minutes.Fill("分", 60, time.Minutes);
        Seconds.Fill("秒", 60, time.Seconds);
        (HoursOverlay.SourceElement, MinutesOverlay.SourceElement, SecondsOverlay.SourceElement) = (Hours, Minutes, Seconds);
        Loaded += (_, _) => Hours.Focus(FocusState.Programmatic);
    }

    /// <summary>点了 ✓，给出选的时间；点了 ✕ 是 null。</summary>
    internal event Action<TimeSpan?>? Answered;

    private void OnAccept(object sender, RoutedEventArgs e) => Accept();
    private void OnDismiss(object sender, RoutedEventArgs e) => Answered?.Invoke(null);
    private void Accept() => Answered?.Invoke(new(Hours.Value, Minutes.Value, Seconds.Value));

    private void OnKey(object sender, KeyRoutedEventArgs e)
    {
        Wheel[] wheels = [Hours, Minutes, Seconds];
        if (Array.IndexOf(wheels, e.OriginalSource) is not (>= 0 and var at)) return;
        e.Handled = true;
        switch (e.Key)
        {
            case VirtualKey.Left when at > 0: wheels[at - 1].Focus(FocusState.Keyboard); break;
            case VirtualKey.Right when at < 2: wheels[at + 1].Focus(FocusState.Keyboard); break;
            case VirtualKey.Enter: Accept(); break;
            default: e.Handled = false; break;
        }
    }
}
