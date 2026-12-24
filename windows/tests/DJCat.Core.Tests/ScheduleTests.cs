using System.Text.Json.Nodes;
using DJCat.Core.Schedule;
using DJCat.Core.Settings;
using DJCat.Core.Time;

namespace DJCat.Core.Tests;

public sealed class ScheduleTests : IDisposable
{
    private readonly TemporaryFolder _temporary = new();
    private readonly FakeTime _time = new(new(2026, 10, 23, 0, 0, 0, TimeSpan.FromHours(8))); // 星期五零点
    private readonly SettingsFile _file;
    private readonly AppSettings _settings;
    private readonly Clock _clock;
    private readonly TaskList<BroadcastTask> _broadcasts, _shutdowns;
    private readonly Scheduler _scheduler;
    private readonly List<string> _ran = [];

    public ScheduleTests()
    {
        _file = new(Path.Combine(_temporary.Path, "UserConfig.json"));
        _settings = new(_file, true);
        _clock = new(_settings.Time, _time);
        _broadcasts = new(_settings.Schedule.BroadcastTasks, _settings.Schedule.BroadcastTasksEnabled, BroadcastTask.Read, t => t.Write());
        _shutdowns = new(_settings.Schedule.ShutdownTasks, _settings.Schedule.ShutdownTasksEnabled, BroadcastTask.Read, t => t.Write());
        _scheduler = new(_clock, _time);
        _scheduler.Add(ScheduledTaskKind.Broadcast, _broadcasts, Scheduler.CatchUp, t => _ran.Add(t.Name));
        _scheduler.Add(ScheduledTaskKind.Shutdown, _shutdowns, Scheduler.ShutdownCatchUp, t => _ran.Add(t.Name));
    }

    public void Dispose()
    {
        _file.Dispose();
        _temporary.Dispose();
    }

    private static BroadcastTask Task(string name, string time, params int[] weeks) => BroadcastTask.New(TimeSpan.Parse(time)) with { Name = name, Weeks = weeks.Length > 0 ? new(weeks) : ScheduledTask.EveryDay };

    /// <summary>时间到了这一刻，看一次；返回到目前为止做过的。</summary>
    private string At(string time, int day = 23)
    {
        _time.Utc = new DateTimeOffset(2026, 10, day, 0, 0, 0, TimeSpan.FromHours(8)) + TimeSpan.Parse(time);
        _scheduler.Check();
        return string.Join(" ", _ran);
    }

    [Fact]
    public void ATaskRunsOnceWhenItsSecondComes()
    {
        _broadcasts.Add(Task("铃", "08:00:00"));
        Assert.Equal("", At("07:59:59.9"));
        Assert.Equal("铃", At("08:00:00.1"));
        Assert.Equal("铃", At("08:00:00.9"));
        Assert.Equal("铃", At("08:00:01"));
        Assert.Equal("铃 铃", At("08:00:00.1", day: 24));
    }

    [Fact]
    public void OnlyOnTheChosenDaysWhileSwitchedOn()
    {
        _broadcasts.Add(Task("星期五", "08:00:00", 4));
        _broadcasts.Add(Task("别的天", "08:00:00", 0, 1, 2, 3, 5, 6));
        _broadcasts.Add(Task("关着", "08:00:00") with { Enabled = false });
        Assert.Equal("星期五", At("08:00:00"));
        _settings.Schedule.BroadcastTasksEnabled.Value = false;
        Assert.Equal("星期五", At("08:00:00", day: 24));
        _settings.Schedule.BroadcastTasksEnabled.Value = true;
        Assert.Equal("星期五", At("08:00:01", day: 24)); // 总开关关着时错过的不补
    }

    [Fact]
    public void ShortBlocksAreCaughtUpLongSleepsAreNot()
    {
        _broadcasts.Add(Task("播报", "08:00:00"));
        _shutdowns.Add(Task("关机", "08:00:00"));
        At("07:59:58");
        Assert.Equal("播报", At("08:00:07")); // 关机只补五秒
        _ran.Clear();
        At("07:59:58", day: 24);
        Assert.Equal("播报 关机", At("08:00:04", day: 24));
        _ran.Clear();
        At("07:59:58", day: 25);
        Assert.Equal("", At("08:01:30", day: 25));
    }

    [Fact]
    public void CatchingUpCrossesMidnight()
    {
        _broadcasts.Add(Task("零点前", "23:59:59", 4));
        _broadcasts.Add(Task("零点", "00:00:00", 5));
        At("23:59:50");
        Assert.Equal("零点前 零点", At("00:00:10", day: 24));
    }

    [Fact]
    public void GoingBackInTimeRepeatsNothing()
    {
        _broadcasts.Add(Task("铃", "08:00:00"));
        At("08:00:00");
        for (var second = 50; second < 60; second++) At($"07:59:{second}");
        Assert.Equal("铃", At("08:00:00.5"));
    }

    [Fact]
    public void IdenticalTasksEachRun()
    {
        _broadcasts.Add(Task("铃", "08:00:00"));
        _broadcasts.Add(Task("铃", "08:00:00"));
        Assert.Equal("铃 铃", At("08:00:00"));
        Assert.Equal("铃 铃", At("08:00:00.5"));
    }

    [Fact]
    public void EachKindFollowsItsOwnTime()
    {
        _settings.Time.OffsetEnabled.Value = true;
        _clock.SetOffset(-3);
        _settings.Time.OffsetExemptions.Value = new(["shutdown"]);
        _broadcasts.Add(Task("铃", "08:00:00"));
        _shutdowns.Add(Task("关机", "08:00:00"));
        At("07:59:59.5");
        Assert.Equal("关机", At("08:00:00.5"));
        Assert.Equal("关机", At("08:00:02.9"));
        Assert.Equal("关机 铃", At("08:00:03.1"));
    }

    [Fact]
    public async Task ItLooksRightAfterEverySecond()
    {
        SynchronizationContext.SetSynchronizationContext(null);
        _broadcasts.Add(Task("铃", "00:00:02"));
        using var stop = new CancellationTokenSource();
        _time.Utc += TimeSpan.FromSeconds(0.7);
        var running = _scheduler.Run(stop.Token);
        _time.Pass(TimeSpan.FromSeconds(0.302));
        Assert.Empty(_ran);
        _time.Pass(TimeSpan.FromSeconds(0.9));
        Assert.Empty(_ran);
        for (var i = 0; i < 200 && _ran.Count == 0; i++)
        {
            await System.Threading.Tasks.Task.Delay(5);
            if (_time.Waiting > 0) _time.Pass(TimeSpan.FromMilliseconds(50));
        }
        Assert.Equal(["铃"], _ran);
        stop.Cancel();
        await running.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Pro5TasksReadAndWriteBackTheSame()
    {
        const string stored = """[{"name":"中午","time":"12:30:05","weeks":[0,2,6],"enabled":true,"type":"Edge TTS（需要联网）","content":"下课了","file":"D:/铃.mp3","repeat":2,"volume":80,"voice":"zh-CN-YunxiNeural"}]""";
        _settings.Schedule.BroadcastTasks.Value = new(stored);
        var task = Assert.Single(_broadcasts.All);
        Assert.Equal(new BroadcastTask("中午", new(12, 30, 5), new([0, 2, 6]), true, BroadcastSource.EdgeSpeech, "下课了", "D:/铃.mp3", 2, 80, "zh-CN-YunxiNeural"), task);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(stored), new JsonArray(task.Write())));
    }

    [Fact]
    public void OldTasksWithoutVolumeOrVoiceStillPlayAndBadTimesNeverFire()
    {
        _settings.Schedule.BroadcastTasks.Value = new("""[{"name":"","time":"坏的","weeks":[0,1,2,3,4,5,6],"enabled":true,"type":"本地音频","content":"","file":"a.wav","repeat":1}, 3]""");
        var task = Assert.Single(_broadcasts.All);
        Assert.Equal((ScheduledTask.Unnamed, false, 100, BroadcastTask.DefaultVoice), (task.Name, task.Enabled, task.Volume, task.Voice));
        Assert.Equal("", At("00:00:00"));
    }

    [Fact]
    public void NewTasksGoFirstAndEditsStayInPlace()
    {
        _broadcasts.Add(Task("一", "08:00:00"));
        _broadcasts.Add(Task("二", "08:00:00"));
        _broadcasts.Replace(1, Task("一改", "09:00:00"));
        Assert.Equal(["二", "一改"], _broadcasts.All.Select(t => t.Name));
        _broadcasts.Remove(0);
        Assert.Equal(["一改"], _broadcasts.All.Select(t => t.Name));
        Assert.Equal("一改", (string?)_settings.Schedule.BroadcastTasks.Value.Node()![0]!["name"]);
    }

    [Fact]
    public async Task BroadcastsPlayOneAfterAnotherAndFailuresDoNotStopTheQueue()
    {
        SynchronizationContext.SetSynchronizationContext(null);
        List<string> played = [], failed = [];
        var first = new TaskCompletionSource();
        var queue = new BroadcastQueue((task, _) =>
        {
            played.Add(task.Name);
            return task.Name switch { "一" => first.Task, "二" => throw new IOException("坏了"), _ => System.Threading.Tasks.Task.CompletedTask };
        });
        queue.Failed += (task, e) => failed.Add(task.Name + e.Message);
        var finished = 0;
        queue.Finished += () => finished++;
        System.Threading.Tasks.Task last = System.Threading.Tasks.Task.CompletedTask;
        foreach (var name in (string[])["一", "二", "三"]) last = queue.Add(Task(name, "08:00:00"));
        Assert.Equal(["一"], played);
        first.SetResult();
        await last;
        Assert.Equal(["一", "二", "三"], played);
        Assert.Equal(["二坏了"], failed);
        Assert.Equal(1, finished);
        queue.Stop();
        await queue.Add(Task("四", "08:00:00"));
        Assert.Equal(3, played.Count);
    }
}
