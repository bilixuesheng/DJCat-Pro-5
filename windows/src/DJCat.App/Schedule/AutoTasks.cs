using DJCat.Core;
using DJCat.Core.AppStore;
using DJCat.Core.Home;
using DJCat.Core.Schedule;
using DJCat.Core.Settings;
using DJCat.Core.Time;
using DJCat.Platform;
using Microsoft.UI.Dispatching;

namespace DJCat.App.Schedule;

/// <summary>自动任务里一直在的那一半：主窗口开没开过，都照样到点、照样守着程序。</summary>
internal sealed class AutoTasks
{
    private readonly HomeBoard _board;
    private readonly Clock _clock;

    public AutoTasks(ScheduleSettings settings, HomeBoard board, Clock clock, InstallLocation location, IHomeTaskHost host, Scheduler scheduler)
    {
        (_board, _clock) = (board, clock);
        Tasks = HomeCardTask.ListOf(settings);
        States = new(settings.HomeCardTaskState);
        Runner = new(Tasks, States, host);
        // 正在搬应用时，从旧位置打开的程序会占住文件。
        Guard = new(new GuardHost(), TimeProvider.System, program => location.State == LocationState.Relocating && WindowsPath.IsUnder(program.FullPath, location.Folder));
        settings.HomeCardTasks.Follow(_ => Watch());
        Tasks.Enabled.Changed += _ => Watch();
        States.Changed += () => Changed?.Invoke();
        board.Changed += () => Changed?.Invoke();
        Runner.Failed += (name, problem) => Failed?.Invoke(name, problem);
        var queue = DispatcherQueue.GetForCurrentThread();
        Guard.Stopped += (id, stop) => queue.TryEnqueue(() =>
        {
            Changed?.Invoke();
            if (Tasks.All.FirstOrDefault(t => t.Id == id) is { } task) Failed?.Invoke(task.Name, stop.Message);
        });
        scheduler.Add(ScheduledTaskKind.HomeCard, Tasks, Scheduler.CatchUp, Run);
        scheduler.Add(ScheduledTaskKind.HomeCard, new IntervalTasks(Tasks, States, clock).Take, Run);

        async void Run(HomeCardTask task) => await Runner.Run(task);
    }

    public TaskList<HomeCardTask> Tasks { get; }
    public TaskStates States { get; }
    public HomeTaskRunner Runner { get; }
    public ProcessGuard Guard { get; }

    /// <summary>任务做到哪了、守护停没停，或者主页卡片变了；任务自己的改动不算。</summary>
    public event Action? Changed;

    /// <summary>没做成：任务的名字和原因。</summary>
    public event Action<string, string>? Failed;

    /// <summary>开着的守护里有没有这个文件夹里的程序。</summary>
    public bool IsGuarding(string folder) => Tasks.Enabled.Value && Tasks.All.Any(t => t is { Enabled: true, Trigger: TaskTrigger.Guard } && WindowsPath.IsUnder(t.Program.FullPath, folder));

    public string Describe(HomeCardTask task) => task.Describe(_clock.ScheduledTaskNow(ScheduledTaskKind.HomeCard), States[task.Id].Wallpaper, key => _board.Cards.Any(c => c.Key == key), Guard.StopOf(task.Id));

    /// <summary>目标卡片改了名字，记下的跟着改。</summary>
    public HomeCardTask Renew(HomeCardTask task) => _board.Cards.FirstOrDefault(c => c.Key == task.TargetKey) is { } card ? task with { TargetTitle = card.Title } : task;

    private void Watch() => Guard.Follow(Tasks.All, Tasks.Enabled.Value);
}
