using DJCat.Core.Diagnostics;

namespace DJCat.Core.Schedule;

public enum ShutdownAnswer { Now, Wait, Skip }

/// <summary>开着的一次提醒：还剩几秒，点了什么。</summary>
public sealed class ShutdownPrompt(ShutdownTask task)
{
    private readonly TaskCompletionSource<ShutdownAnswer> _answer = new();

    public ShutdownTask Task => task;
    public int Remaining { get; private set; } = task.WaitSeconds;
    /// <summary>有了答案，提醒就该收起来。</summary>
    public Task<ShutdownAnswer> Answered => _answer.Task;
    public event Action? Ticked;

    public void Answer(ShutdownAnswer answer) => _answer.TrySetResult(answer);

    internal void Tick()
    {
        if (--Remaining <= 0) Answer(ShutdownAnswer.Now);
        else Ticked?.Invoke();
    }
}

public interface IShutdownHost
{
    /// <summary>把提醒摆到屏幕上，直到 <see cref="ShutdownPrompt.Answered"/>。</summary>
    void Show(ShutdownPrompt prompt);

    /// <summary>关掉这台电脑，返回关不了的原因。</summary>
    Task<string?> ShutDown();
}

/// <summary>到点以后的事：提醒、等一分钟再提醒、关机。同时到点的一个一个问。在界面线程上用。</summary>
public sealed class ShutdownRunner(TaskList<ShutdownTask> tasks, IShutdownHost host, TimeProvider time)
{
    private static readonly TimeSpan OneSecond = TimeSpan.FromSeconds(1), OneMinute = TimeSpan.FromMinutes(1);
    private readonly SemaphoreSlim _turn = new(1);
    private readonly CancellationTokenSource _stop = new();

    /// <summary>没关成，附上原因。</summary>
    public event Action<string>? Failed;

    public async Task Run(ShutdownTask task)
    {
        try
        {
            // 等着的时候任务可能被关掉、改掉或者删掉了，那就不关了。
            while (tasks.Enabled.Value && tasks.All.Contains(task))
            {
                var answer = task.Prompts ? await Ask(task) : ShutdownAnswer.Now;
                Log.Info($"定时关机“{task.Name}”：{answer switch { ShutdownAnswer.Now => "关机", ShutdownAnswer.Wait => "等一分钟", _ => "这次不关" }}");
                if (answer == ShutdownAnswer.Now && await host.ShutDown() is { } problem) Failed?.Invoke(problem);
                if (answer != ShutdownAnswer.Wait || !await Pass(OneMinute)) return;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Error($"定时关机“{task.Name}”出错", e); }
    }

    /// <summary>电教猫要退出了：收起提醒，不再问。</summary>
    public void Stop() => _stop.Cancel();

    private async Task<ShutdownAnswer> Ask(ShutdownTask task)
    {
        await _turn.WaitAsync(_stop.Token);
        var prompt = new ShutdownPrompt(task);
        try
        {
            _stop.Token.ThrowIfCancellationRequested(); // 退出时前一个收起来，正好轮到这一个
            host.Show(prompt);
            while (true)
            {
                var second = Pass(OneSecond);
                if (await Task.WhenAny(prompt.Answered, second) == prompt.Answered) return await prompt.Answered;
                if (await second) prompt.Tick();
                else return ShutdownAnswer.Skip; // 睡了一觉醒来，昨晚的关机不能今天做
            }
        }
        finally
        {
            prompt.Answer(ShutdownAnswer.Skip); // 还开着的话收起来
            _turn.Release();
        }
    }

    /// <summary>等这么久。</summary>
    /// <returns>电脑中途睡过就是假的。</returns>
    private async Task<bool> Pass(TimeSpan delay)
    {
        var start = time.GetTimestamp();
        await Task.Delay(delay, time, _stop.Token);
        return time.GetElapsedTime(start) < delay + Scheduler.CatchUp;
    }
}
