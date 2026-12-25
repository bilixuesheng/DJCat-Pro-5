using DJCat.App.Preferences;
using DJCat.App.Shell;
using DJCat.Core.Schedule;
using DJCat.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Schedule;

/// <summary>Shutdown Task 的表单。</summary>
internal sealed class ShutdownForm : TaskForm<ShutdownTask>
{
    private readonly TextBox _name, _title, _message;
    private readonly SecondsTimePicker _time;
    private readonly Func<EquatableList<int>> _days;
    private readonly NumberBox _wait;
    private bool _prompts, _canSkip;

    public ShutdownForm(ShutdownTask task)
    {
        (_prompts, _canSkip) = (task.Prompts, task.CanSkip);
        Add("EDIT", "任务名称", _name = Line("任务名称", task.Name, "例如：每日关机"), "设置该关机任务的标题");
        Group("什么时候");
        Add("ALBUM", "关机时间", _time = Clock("关机时间", task.Time), "设置触发关机任务的时间");
        (var week, _days) = Week(task.Weeks);
        Add("CALENDAR", "重复频率", week, EveryWeek);
        Group("到点以后");
        Add("INFO", "提示关机", Switch("提示关机", _prompts, on => _prompts = on), "到时间后先显示关机提醒");
        Add("FONT", "提示大标题", _title = Line("提示大标题", task.Title, ShutdownTask.DefaultTitle), "设置关机提醒的大标题", () => _prompts);
        Add("MESSAGE", "提示正文", _message = Line("提示正文", task.Message, ShutdownTask.DefaultMessage), "设置关机提醒的正文", () => _prompts);
        Add("CANCEL", "本次不关机", Switch("本次不关机", _canSkip, on => _canSkip = on), "在提醒中显示“本次不关机”按钮", () => _prompts);
        _wait = Number("等待操作时间", task.WaitSeconds, ShutdownTask.ShortestWait, ShutdownTask.LongestWait);
        Add("STOP_WATCH", "等待操作时间", new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _wait, new TextBlock { Text = "秒", VerticalAlignment = VerticalAlignment.Center } } }, "无操作时自动关机前等待的时间", () => _prompts);
    }

    public override ShutdownTask Value => new(NameOr(_name), _time.Time, _days(), true, _prompts, Or(_title, ShutdownTask.DefaultTitle), Or(_message, ShutdownTask.DefaultMessage), _canSkip, (int)_wait.Value);

    private static string Or(TextBox box, string usual) => box.Text.Trim() is { Length: > 0 } text ? text : usual;

    private FrameworkElement Switch(string name, bool on, Action<bool> switched)
    {
        var (view, set) = Items.Switch(name, now =>
        {
            switched(now);
            Touch();
        });
        set(on);
        return view;
    }
}
