using DJCat.Core.Diagnostics;
using DJCat.Core.Home;

namespace DJCat.Core.Schedule;

/// <summary>自动任务要做的事，真的去做的那一头。</summary>
public interface IHomeTaskHost
{
    /// <summary>打开一张主页卡片，返回做完的时候。没有这张卡片，或者同一张自定义卡片还没跑完，返回 null。</summary>
    Task? Open(string card);

    /// <summary>关掉一张 Default Home Card 打开的东西；没开着就什么都不做。</summary>
    void Close(string card);

    /// <summary>执行一个动作，返回失败的原因。</summary>
    Task<string?> Execute(HomeAction action, CancellationToken cancel);

    /// <summary>换壁纸，返回失败的原因。可能要等一会儿，在后台线程里调用。</summary>
    string? SetWallpaper(string picture);
}

/// <summary>执行自动任务。同一条还没做完时不再做第二遍。在界面线程上用，费时的事自己放到后台。</summary>
public sealed class HomeTaskRunner(TaskList<HomeCardTask> tasks, TaskStates states, IHomeTaskHost host)
{
    private readonly Dictionary<string, Task> _running = [];
    private readonly CancellationTokenSource _stop = new();

    /// <summary>没做成：任务的名字和原因。</summary>
    public event Action<string, string>? Failed;

    /// <summary>软件启动了、要退出了：做在等这件事的那些，做完才返回。</summary>
    public Task Happened(SoftwareEvent what) =>
        Task.WhenAll((tasks.Enabled.Value ? tasks.All : []).Where(t => t is { Enabled: true, Trigger: TaskTrigger.Software } && t.Event == what).Select(Run));

    /// <summary>做一遍；进程守护不归这里。</summary>
    public async Task Run(HomeCardTask task)
    {
        if (_stop.IsCancellationRequested) return;
        if (task.Mode == TaskMode.Card)
        {
            await UseCard(task);
            return;
        }
        if (_running.ContainsKey(task.Id))
        {
            Log.Warn($"自动任务“{task.Name}”还没做完，跳过这一次");
            return;
        }
        var state = states[task.Id];
        var work = Task.Run(() => task.Mode == TaskMode.Actions ? RunActions(task) : Task.FromResult(ChangeWallpaper(task.Wallpaper, state)));
        _running[task.Id] = work;
        var (problems, shown) = await work;
        _running.Remove(task.Id);
        if (shown is not null) states[task.Id] = states[task.Id] with { Wallpaper = shown, WallpaperNext = "" };
        if (problems.Length > 0 && !_stop.IsCancellationRequested) Failed?.Invoke(task.Name, problems);
    }

    private async Task UseCard(HomeCardTask task)
    {
        if (task.TargetKey == HomeCardTask.Card) Failed?.Invoke(task.Name, "不能把自动任务自身设为目标卡片。");
        else if (task.Closes) host.Close(task.TargetKey);
        else if (host.Open(task.TargetKey) is { } work) await work;
        else Failed?.Invoke(task.Name, "目标主页卡片不存在，或同一自定义卡片仍在运行。");
    }

    private async Task<(string Problems, string? Shown)> RunActions(HomeCardTask task)
    {
        if (task.Actions.Count == 0) return ("自定义任务没有可执行动作。", null);
        var problems = await ActionSequence.Run(() => tasks.All.FirstOrDefault(t => t.Id == task.Id && t.Mode == TaskMode.Actions)?.Actions, host.Execute, _stop.Token).ConfigureAwait(false);
        return (string.Join("；", problems), null);
    }

    /// <summary>换一张，返回失败的原因和轮换到了哪张。</summary>
    private (string Problems, string? Shown) ChangeWallpaper(WallpaperPlan plan, TaskState state)
    {
        if (plan.Rotates ? plan.Rotation.Count == 0 : plan.Fixed.Length == 0) return (plan.Rotates ? "轮换列表里没有图片" : "没有选择壁纸图片", null);
        var picture = plan.Rotates ? plan.Next(state.Wallpaper, state.WallpaperNext, Exists) : plan.Fixed;
        if (picture is null) return ("轮换列表里的图片都找不到了", null);
        if (!Exists(picture)) return ($"找不到壁纸图片 {picture}", null);
        string? problem;
        try { problem = host.SetWallpaper(Environment.ExpandEnvironmentVariables(picture)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { problem = e.Reason(); }
        return (problem ?? "", problem is null && plan.Rotates ? picture : null);
    }

    /// <summary>图片、程序还在不在；路径里可以有环境变量。</summary>
    public static bool Exists(string file) => File.Exists(Environment.ExpandEnvironmentVariables(file));

    /// <summary>退出时：全部停下，最多等一秒。</summary>
    public void Stop()
    {
        _stop.Cancel();
        Task.WaitAll([.. _running.Values], 1000);
    }
}
