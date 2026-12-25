using DJCat.App.Shell;
using DJCat.Core.Schedule;
using DJCat.Core.Time;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Schedule;

/// <summary>定时关机：Shutdown Task 的列表。</summary>
public sealed partial class ShutdownPage : Page, ITaskPage
{
    private readonly Bindings _bindings = new();

    public ShutdownPage()
    {
        InitializeComponent();
        var clock = App.Services.Clock;
        Board.Show(new TaskKind<ShutdownTask>("定时关机", "POWER_BUTTON", "添加关机任务", "还没有设置关机任务哦 ~", App.Services.Schedule.Shutdowns, () => ShutdownTask.New(clock.ScheduledTaskNow(ScheduledTaskKind.Shutdown).TimeOfDay),
            (task, _) => new ShutdownForm(task), _ => []), _bindings);
    }

    TaskBoard ITaskPage.Board => Board;

    event Notice? ITaskPage.Noticed { add { } remove { } } // 没有要说的

    bool IReleasable.CanRelease => true; // 改了就已经存了
    public void Dispose() => _bindings.Dispose();
    void ITaskPage.NotifyShown() => _bindings.NotifyShown();
}
