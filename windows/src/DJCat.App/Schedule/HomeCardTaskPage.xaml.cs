using DJCat.App.Shell;
using DJCat.Core.Schedule;
using DJCat.Core.Time;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Schedule;

/// <summary>自动任务：Home Card Task 的列表。</summary>
public sealed partial class HomeCardTaskPage : Page, ITaskPage
{
    private readonly Bindings _bindings = new();

    public HomeCardTaskPage()
    {
        InitializeComponent();
        var (clock, auto) = (App.Services.Clock, App.Services.Schedule.Auto);
        Board.Show(new TaskKind<HomeCardTask>("自动任务", "HISTORY", "添加自动任务", "还没有设置自动任务哦 ~", auto.Tasks, () => HomeCardTask.New(clock.ScheduledTaskNow(ScheduledTaskKind.HomeCard)),
            (task, place) => new HomeCardTaskForm(task, place, auto, (severity, title, message, seconds) => Noticed?.Invoke(severity, title, message, seconds)), _ => []) { Describe = auto.Describe, Confirm = "保存", Renew = auto.Renew }, _bindings);
        auto.Changed += Board.Renew;
        _bindings.OnDispose(() => auto.Changed -= Board.Renew);
        _bindings.Shown += Board.Renew; // “下次 今天 10:00”过了时候
    }

    TaskBoard ITaskPage.Board => Board;

    /// <summary>要弹一条提示。</summary>
    public event Notice? Noticed;

    bool IReleasable.CanRelease => true; // 改了就已经存了
    public void Dispose() => _bindings.Dispose();
    void ITaskPage.NotifyShown() => _bindings.NotifyShown();
}
