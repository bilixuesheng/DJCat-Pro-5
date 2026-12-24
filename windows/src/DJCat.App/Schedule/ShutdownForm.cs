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
        Add("EDIT", "任务名称", _name = Line("任务名称", task.Name, "例如：每日关机"));
        Group("什么时候");
        Add("ALBUM", "关机时间", _time = Clock("关机时间", task.Time));
        (var week, _days) = Week(task.Weeks);
        Add("CALENDAR", "重复频率", week);
        Group("到点以后");
        Add("INFO", "先提醒", Switch("先提醒", _prompts, on => _prompts = on), description: "关掉就到点直接关机");
        Add("FONT", "提醒标题", _title = Line("提醒标题", task.Title, ShutdownTask.DefaultTitle), () => _prompts);
        Add("MESSAGE", "提醒正文", _message = Line("提醒正文", task.Message, ShutdownTask.DefaultMessage), () => _prompts);
        Add("STOP_WATCH", "等待时间", _wait = Number("等待时间", task.WaitSeconds, ShutdownTask.ShortestWait, ShutdownTask.LongestWait), () => _prompts, "没人点的话，过这么多秒自动关机");
        Add("CANCEL", "可以跳过", Switch("可以跳过", _canSkip, on => _canSkip = on), () => _prompts, "提醒里有「本次不关机」按钮");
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
