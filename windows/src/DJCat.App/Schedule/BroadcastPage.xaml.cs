using DJCat.App.Home;
using DJCat.App.Shell;
using DJCat.Core.Schedule;
using DJCat.Core.Time;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Schedule;

/// <summary>定时播报：Broadcast Task 的列表。</summary>
public sealed partial class BroadcastPage : Page, ITaskPage
{
    private readonly Bindings _bindings = new();

    public BroadcastPage()
    {
        InitializeComponent();
        var (clock, schedule) = (App.Services.Clock, App.Services.Schedule);
        Board.Show(new TaskKind<BroadcastTask>("定时播报", "MEGAPHONE", "添加播报任务", "还没有设置播报任务哦 ~", schedule.Broadcasts, () => BroadcastTask.New(clock.ScheduledTaskNow(ScheduledTaskKind.Broadcast).TimeOfDay),
            (task, _) => new BroadcastForm(task, schedule.Edge, (severity, title, message, seconds) => Noticed?.Invoke(severity, title, message, seconds)), task => new[] { TryOut(task) }), _bindings);
    }

    TaskBoard ITaskPage.Board => Board;

    /// <summary>要弹一条提示。</summary>
    public event Notice? Noticed;

    bool IReleasable.CanRelease => true; // 改了就已经存了
    public void Dispose() => _bindings.Dispose();
    void ITaskPage.NotifyShown() => _bindings.NotifyShown();

    /// <summary>照现在的配置放一遍；放完之前按不动，多点几下也只放一遍。</summary>
    private static Button TryOut(Func<BroadcastTask> task)
    {
        var button = CardFace.Button("PLAY", "试听配置");
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            await App.Services.Schedule.Audio.Add(task());
            button.IsEnabled = true;
        };
        return button;
    }
}

/// <summary>三类任务的页面，主窗口一样地接。</summary>
internal interface ITaskPage : IReleasable
{
    TaskBoard Board { get; }
    event Notice? Noticed;
    void NotifyShown();
}
