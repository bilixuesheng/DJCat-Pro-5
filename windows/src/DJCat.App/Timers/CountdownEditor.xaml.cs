using DJCat.App.Preferences;
using DJCat.App.Shell;
using DJCat.Core.Home;
using DJCat.Core.Time;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Timers;

/// <summary>设定一场考试倒计时。填的内容不存盘，软件开着期间一直留着。</summary>
public sealed partial class CountdownEditor : UserControl, IReleasable
{
    private static readonly CountdownPlan s_untouched = new(CountdownPlan.DefaultTitle, CountdownPlan.DefaultEndTitle, 3600, true);
    private readonly TextBox _title = Line("倒计时标题", CountdownPlan.DefaultTitle), _endTitle = Line("结束时标题", CountdownPlan.DefaultEndTitle);
    private readonly SecondsTimePicker _length = new("倒计时时长") { Time = TimeSpan.FromSeconds(s_untouched.Seconds) };
    private readonly ToggleSwitch _voice = new() { IsOn = true, OnContent = "", OffContent = "", MinWidth = 0, Margin = new(0, 0, -12, 0) };

    internal CountdownEditor()
    {
        InitializeComponent();
        (BackIcon.Glyph, StartIcon.Glyph) = (IconLibrary.Glyph("RETURN"), IconLibrary.Glyph("PLAY"));
        AutomationProperties.SetName(_voice, "语音播报");
        Add("FONT", "倒计时标题", "显示在倒计时上方", _title);
        Add("FONT", "结束时标题", "倒计时结束后显示在上方", _endTitle);
        Add("STOP_WATCH", "倒计时时长", "设置倒计时的时、分、秒", _length);
        Add("VOLUME", "语音播报", "剩余 15 分钟与倒计时结束时播放提示音", _voice);

        void Add(string icon, string title, string description, FrameworkElement control) =>
            Cards.Children.Add(new Border { Style = (Style)Application.Current.Resources["CardPlateStyle"], Child = new SettingCard(icon, title, description, control) });
    }

    /// <summary>填的内容只在这里有，改过就留着。</summary>
    bool IReleasable.CanRelease => Plan == s_untouched;

    public void Dispose() { }

    private CountdownPlan Plan => new(Or(_title.Text, CountdownPlan.DefaultTitle), Or(_endTitle.Text, CountdownPlan.DefaultEndTitle), (int)_length.Time.TotalSeconds, _voice.IsOn);

    /// <summary>点了「开始倒计时」。</summary>
    internal event Action<CountdownPlan>? Submitted;

    /// <summary>点了「返回」。</summary>
    internal event Action? Left;

    private static TextBox Line(string name, string text)
    {
        var box = new TextBox { Text = text, PlaceholderText = text, Width = 240 };
        AutomationProperties.SetName(box, name);
        return box;
    }

    private void OnBack(object sender, RoutedEventArgs e) => Left?.Invoke();

    private async void OnStart(object sender, RoutedEventArgs e)
    {
        var plan = Plan;
        if (plan.Seconds == 0)
        {
            await new ContentDialog
            {
                XamlRoot = XamlRoot, RequestedTheme = ActualTheme, Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"],
                Title = "无法开始", Content = "倒计时时长不能为 0，请先设置时长。", CloseButtonText = "确定", DefaultButton = ContentDialogButton.Close,
            }.ShowAsync();
            return;
        }
        Submitted?.Invoke(plan);
    }

    private static string Or(string text, string fallback) => text.Trim() is { Length: > 0 } written ? written : fallback;
}
