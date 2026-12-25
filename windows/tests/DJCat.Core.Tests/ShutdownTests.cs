using System.Text.Json.Nodes;
using DJCat.Core.Schedule;
using DJCat.Core.Settings;

namespace DJCat.Core.Tests;

public sealed class ShutdownTests : IDisposable, IShutdownHost
{
    private readonly TemporaryFolder _temporary = new();
    private readonly FakeTime _time = new(new(2026, 10, 23, 22, 0, 0, TimeSpan.FromHours(8)));
    private readonly SettingsFile _file;
    private readonly TaskList<ShutdownTask> _tasks;
    private readonly ShutdownRunner _runner;
    private readonly List<ShutdownPrompt> _prompts = [];
    private readonly List<string> _failures = [];
    private int _shutdowns;
    private string? _problem;

    public ShutdownTests()
    {
        _file = new(_temporary.File("UserConfig.json"));
        var settings = new AppSettings(_file, true).Schedule;
        _tasks = new(settings.ShutdownTasks, settings.ShutdownTasksEnabled, ShutdownTask.Read, t => t.Write());
        _runner = new(_tasks, this, _time);
        _runner.Failed += _failures.Add;
    }

    public void Dispose()
    {
        _file.Dispose();
        _temporary.Dispose();
    }

    void IShutdownHost.Show(ShutdownPrompt prompt) => _prompts.Add(prompt);

    Task<string?> IShutdownHost.ShutDown()
    {
        _shutdowns++;
        return Task.FromResult(_problem);
    }

    private static ShutdownTask Soon(string name = "放学") => ShutdownTask.New(TimeSpan.FromHours(22)) with { Name = name, WaitSeconds = 5 };

    private Task Due(ShutdownTask task)
    {
        if (!_tasks.All.Contains(task)) _tasks.Add(task);
        return _runner.Run(task);
    }

    private void Seconds(int count)
    {
        for (var i = 0; i < count; i++) _time.Pass(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void ReadsAndWritesWhatPro5Stores()
    {
        var stored = (JsonObject)JsonNode.Parse("""
            {"name":"每日关机","time":"22:10:05","weeks":[0,4],"notify":true,"promptTitle":"该走了","promptMessage":"关灯锁门","allowSkip":false,"waitSeconds":60,"enabled":true}
            """)!;
        var task = ShutdownTask.Read(stored);
        Assert.Equal(new("每日关机", new(22, 10, 5), new([0, 4]), true, true, "该走了", "关灯锁门", false, 60), task);
        Assert.True(JsonNode.DeepEquals(stored, task.Write()));
        Assert.Equal("关机时间：22:10:05", task.Summary);
    }

    [Fact]
    public void WhatIsMissingIsTheUsual()
    {
        var task = ShutdownTask.Read(new() { ["time"] = "22:00:00", ["enabled"] = true, ["promptTitle"] = "", ["waitSeconds"] = 9999 });
        Assert.Equal(ShutdownTask.New(TimeSpan.FromHours(22)) with { Name = ScheduledTask.Unnamed, Weeks = new([]), WaitSeconds = 300 }, task);
        Assert.False(ShutdownTask.Read(new() { ["time"] = "坏的", ["enabled"] = true }).Enabled); // 读不懂时间的不能在零点关机
    }

    [Fact]
    public async Task ShutsDownAtOnceWithoutAsking()
    {
        await Due(Soon() with { Prompts = false });
        Assert.Equal((0, 1), (_prompts.Count, _shutdowns));
    }

    [Fact]
    public async Task ShutsDownWhenNobodyAnswers()
    {
        var due = Due(Soon());
        var prompt = Assert.Single(_prompts);
        List<int> shown = [];
        prompt.Ticked += () => shown.Add(prompt.Remaining);
        Seconds(4);
        Assert.Equal([4, 3, 2, 1], shown);
        Assert.Equal((false, 0), (due.IsCompleted, _shutdowns));
        Seconds(1);
        await due;
        Assert.Equal((ShutdownAnswer.Now, 1), (await prompt.Answered, _shutdowns));
    }

    [Fact]
    public async Task SkippingLeavesItForNextTime()
    {
        var due = Due(Soon());
        _prompts[0].Answer(ShutdownAnswer.Skip);
        await due;
        Seconds(120);
        Assert.Equal((1, 0), (_prompts.Count, _shutdowns));
        Assert.True(_tasks.All.Single().Enabled);
    }

    [Fact]
    public async Task WaitingAsksAgainAMinuteLater()
    {
        var due = Due(Soon());
        _prompts[0].Answer(ShutdownAnswer.Wait);
        Seconds(59);
        Assert.Single(_prompts);
        Seconds(1);
        Assert.Equal((2, 5), (_prompts.Count, _prompts[1].Remaining)); // 重新数
        _prompts[1].Answer(ShutdownAnswer.Now);
        await due;
        Assert.Equal(1, _shutdowns);
    }

    [Fact]
    public async Task ATaskRemovedOrSwitchedOffWhileWaitingIsDropped()
    {
        var due = Due(Soon());
        _prompts[0].Answer(ShutdownAnswer.Wait);
        _tasks.Remove(0);
        Seconds(61);
        await due;

        due = Due(Soon());
        _prompts[1].Answer(ShutdownAnswer.Wait);
        _tasks.Enabled.Value = false;
        Seconds(61);
        await due;
        Assert.Equal((2, 0), (_prompts.Count, _shutdowns));
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task WakingUpNeverRunsLastNightsShutdown(bool waiting)
    {
        var due = Due(Soon());
        if (waiting) _prompts[0].Answer(ShutdownAnswer.Wait);
        _time.Pass(TimeSpan.FromHours(9));
        await due;
        Seconds(120);
        Assert.Equal((1, 0), (_prompts.Count, _shutdowns));
        Assert.True(_prompts[0].Answered.IsCompleted); // 提醒也收起来了
    }

    [Fact]
    public async Task TwoAtTheSameTimeAreAskedOneByOne()
    {
        var (first, second) = (Due(Soon("一")), Due(Soon("二")));
        Assert.Equal("一", Assert.Single(_prompts).Task.Name);
        Seconds(3);
        _prompts[0].Answer(ShutdownAnswer.Skip);
        await first;
        Assert.True(SpinWait.SpinUntil(() => _prompts.Count == 2, 5000));
        Assert.Equal(("二", 5), (_prompts[1].Task.Name, _prompts[1].Remaining));
        _prompts[1].Answer(ShutdownAnswer.Skip);
        await second;
    }

    [Fact]
    public async Task QuittingClosesThePromptAndAFailureIsTold()
    {
        _problem = "拒绝访问。";
        await Due(Soon() with { Prompts = false });
        Assert.Equal(["拒绝访问。"], _failures);

        var (open, queued) = (Due(Soon()), Due(Soon("二")));
        _runner.Stop();
        await Task.WhenAll(open, queued);
        Assert.True(Assert.Single(_prompts).Answered.IsCompleted);
        Assert.Equal(1, _shutdowns);
    }
}
