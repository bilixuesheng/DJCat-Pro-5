using System.Globalization;
using System.Text.Json.Nodes;
using DJCat.Core.Home;
using DJCat.Core.Schedule;
using DJCat.Core.Settings;
using DJCat.Core.Time;

namespace DJCat.Core.Tests;

public sealed class HomeCardTaskTests : IHomeTaskHost, IDisposable
{
    private static readonly JsonObject Answers = Golden.Load("tasks");
    private readonly TemporaryFolder _temporary = new();
    private readonly FakeTime _time = new(new(2026, 10, 26, 12, 0, 0, TimeSpan.FromHours(8)));
    private readonly SettingsFile _file;
    private readonly ScheduleSettings _settings;
    private readonly TaskList<HomeCardTask> _tasks;
    private readonly TaskStates _states;
    private readonly IntervalTasks _intervals;
    private readonly HomeTaskRunner _runner;
    private readonly List<string> _did = [], _failures = [];
    private Func<HomeAction, Task<string?>> _execute = _ => Task.FromResult<string?>(null);
    private string? _wallpaperProblem;

    public HomeCardTaskTests()
    {
        _file = new(_temporary.File("UserConfig.json"));
        var settings = new AppSettings(_file, true);
        _settings = settings.Schedule;
        _tasks = HomeCardTask.ListOf(_settings);
        _states = new(_settings.HomeCardTaskState);
        _intervals = new(_tasks, _states, new Clock(settings.Time, _time));
        _runner = new(_tasks, _states, this);
        _runner.Failed += (name, problem) => _failures.Add($"{name}：{problem}");
    }

    public void Dispose()
    {
        _file.Dispose();
        _temporary.Dispose();
    }

    private Task _cardWork = Task.CompletedTask;

    Task? IHomeTaskHost.Open(string card)
    {
        _did.Add($"打开{card}");
        return card == "没有的卡片" ? null : _cardWork;
    }

    void IHomeTaskHost.Close(string card) => _did.Add($"关闭{card}");

    async Task<string?> IHomeTaskHost.Execute(HomeAction action, CancellationToken cancel)
    {
        var problem = await _execute(action);
        lock (_did) _did.Add(action.Target);
        return problem;
    }

    string? IHomeTaskHost.SetWallpaper(string picture)
    {
        lock (_did) _did.Add($"壁纸{Path.GetFileName(picture)}");
        return _wallpaperProblem;
    }

    private static HomeCardTask Rule(string name = "任务") => HomeCardTask.New(new(2026, 10, 26)) with { Id = name, Name = name };

    private static HomeCardTask Every(int count, IntervalUnit unit, string start = "2026-10-26 00:00:00") =>
        Rule() with { Trigger = TaskTrigger.Interval, Interval = new(count, unit, Moment(start)) };

    private static DateTime Moment(string text) => DateTime.ParseExact(text, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private void Only(HomeCardTask task)
    {
        while (_tasks.All.Count > 0) _tasks.Remove(0);
        _tasks.Add(task);
    }

    private int Due(string now) => _intervals.Take(Moment(now)).Count;

    // ---- 读写 ----

    [Fact]
    public void TasksReadTheSameAsPro5()
    {
        _settings.HomeCardTasks.Value = new(Answers["raw"]!.ToJsonString());
        var tasks = HomeCardTask.ListOf(_settings);
        var expected = Answers["tasks"]!.AsArray().Select(n => (JsonObject)n!).ToList();
        Assert.Equal(expected.Count, tasks.All.Count);
        foreach (var (want, task) in expected.Zip(tasks.All))
        {
            var got = task.Write();
            if ((string)want["id"]! == "?") want["id"] = got["id"]!.DeepClone();
            foreach (var (key, value) in want)
            {
                if (key == "enabled" && task.Trigger == TaskTrigger.Time && task.Time == TimeSpan.Zero) continue; // 时间读不懂的 Pro 5 会在零点执行
                Assert.True(JsonNode.DeepEquals(value, got[key]), $"{task.Name} 的 {key}：{got[key]?.ToJsonString()}，Pro 5 是 {value?.ToJsonString()}");
            }
        }
    }

    [Fact]
    public void MissingAndRepeatedIdsAreFilledInForGood()
    {
        _settings.HomeCardTasks.Value = new("""[{"id":"a","name":"一","time":"08:00:00"},{"id":"a","name":"二","time":"08:00:00"},{"name":"三","time":"08:00:00"}]""");
        var first = HomeCardTask.ListOf(_settings).All.Select(t => t.Id).ToList();
        Assert.Equal("a", first[0]);
        Assert.Equal(3, first.Distinct().Count());
        Assert.Equal(first, HomeCardTask.ListOf(_settings).All.Select(t => t.Id));
    }

    [Fact]
    public void AnUnreadableTimeNeverRunsAtMidnight()
    {
        Assert.False(HomeCardTask.Read(new() { ["time"] = "早上" }).Enabled);
        Assert.True(HomeCardTask.Read(new() { ["time"] = "早上", ["trigger"] = "guard" }).Enabled);
    }

    [Fact]
    public void PathsCompareTheSameAsPro5()
    {
        foreach (var path in Answers["paths"]!.AsArray()) Assert.Equal((string)path!["key"]!, WindowsPath.Key((string)path["path"]!));
        Assert.True(WindowsPath.IsUnder(@"D:\应用\Tool\tool.exe", "d:/应用/"));
        Assert.False(WindowsPath.IsUnder(@"D:\应用2\tool.exe", @"D:\应用"));
    }

    // ---- 间隔 ----

    [Fact]
    public void DuePointsAreTheSameAsPro5()
    {
        foreach (var node in Answers["intervals"]!.AsArray())
        {
            var o = node!.AsObject();
            var interval = Interval.Read(o);
            var now = Moment((string)o["now"]!);
            Assert.Equal((string?)o["latest"], interval.Latest(Moment((string)o["after"]!), now)?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            Assert.Equal((string?)o["next"], interval.Next(now).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        }
    }

    [Fact]
    public void ANewRuleStartsCountingFromNow()
    {
        Only(Every(1, IntervalUnit.Day));
        Assert.Equal(0, Due("2026-10-27 10:00:00"));
        Assert.Equal(0, Due("2026-10-27 23:59:59"));
        Assert.Equal(1, Due("2026-10-28 00:00:00"));
        Assert.Equal(0, Due("2026-10-28 00:00:01"));
    }

    [Fact]
    public void ManyMissedDuePointsRunOnlyOnce()
    {
        Only(Every(1, IntervalUnit.Hour, "2026-10-20 00:00:00"));
        Due("2026-10-23 17:30:00");
        Assert.Equal(1, Due("2026-10-26 07:55:00")); // 周末两天没开机，周一开机
        Assert.Equal(0, Due("2026-10-26 07:56:00"));
        Assert.Equal("2026-10-26T07:00:00+08:00", (string?)JsonNode.Parse(_settings.HomeCardTaskState.Value.Text)!["任务"]!["lastDue"]);
        Assert.Equal(1, Due("2026-10-26 08:00:00"));
    }

    [Fact]
    public void MissedRunsSurviveARestart()
    {
        Only(Every(1, IntervalUnit.Day));
        Due("2026-10-26 12:00:00");
        var again = new IntervalTasks(HomeCardTask.ListOf(_settings), new(_settings.HomeCardTaskState), new Clock(new AppSettings(_file, true).Time, _time));
        Assert.Single(again.Take(Moment("2026-10-27 07:55:00")));
    }

    [Fact]
    public void WhatPro5RememberedCarriesOn()
    {
        Only(Every(1, IntervalUnit.Day));
        _settings.HomeCardTaskState.Value = new("""{"任务":{"rule":"2026-10-26 00:00:00|1|day|on","since":"2026-10-26T12:00:00.123456+08:00","lastDue":"2026-10-27T00:00:00+08:00","wallpaper":"C:\\a.jpg"}}""");
        Assert.Equal(0, Due("2026-10-27 23:00:00"));
        Assert.Equal(1, Due("2026-10-28 07:00:00"));
        Assert.Equal(@"C:\a.jpg", _states["任务"].Wallpaper);
    }

    [Fact]
    public void TimeWhileSwitchedOffIsNotCaughtUp()
    {
        var task = Every(1, IntervalUnit.Day);
        Only(task);
        Due("2026-10-26 12:00:00");
        Only(task with { Enabled = false });
        Assert.Equal(0, Due("2026-10-27 12:00:00"));
        Only(task);
        Assert.Equal(0, Due("2026-10-29 12:00:00"));
        Assert.Equal(1, Due("2026-10-30 00:00:00"));

        _tasks.Enabled.Value = false;
        Assert.Equal(0, Due("2026-10-31 12:00:00"));
        _tasks.Enabled.Value = true;
        Assert.Equal(0, Due("2026-11-01 12:00:00"));
        Assert.Equal(1, Due("2026-11-02 00:00:00"));
    }

    [Fact]
    public void ChangingTheIntervalDoesNotRunPointsBeforeTheChange()
    {
        Only(Every(1, IntervalUnit.Day));
        Due("2026-10-26 12:00:00");
        Only(Every(1, IntervalUnit.Minute));
        Assert.Equal(0, Due("2026-10-27 12:00:00"));
        Assert.Equal(1, Due("2026-10-27 12:01:00"));
    }

    [Fact]
    public void RenamingOrChangingTheWallpaperKeepsTheCount()
    {
        Only(Every(1, IntervalUnit.Day));
        Due("2026-10-26 12:00:00");
        Only(Every(1, IntervalUnit.Day) with { Name = "换一个名字", Mode = TaskMode.Wallpaper, Wallpaper = new(false, @"C:\a.jpg", new([])) });
        Assert.Equal(1, Due("2026-10-28 07:00:00"));
    }

    [Fact]
    public void TimeGoingBackRepeatsNothing()
    {
        Only(Every(1, IntervalUnit.Hour));
        Due("2026-10-26 07:30:00");
        Assert.Equal(1, Due("2026-10-26 08:00:00"));
        Assert.Equal(0, Due("2026-10-26 07:40:00"));
        Assert.Equal(0, Due("2026-10-26 08:00:00"));
        Assert.Equal(1, Due("2026-10-26 09:00:00"));
    }

    [Fact]
    public void AClockThatWasYearsAheadStartsOverFromNow()
    {
        Only(Every(1, IntervalUnit.Day));
        Due("2030-01-01 12:00:00");
        Assert.Equal(1, Due("2030-01-02 00:00:00"));
        Assert.Equal(0, Due("2026-10-26 12:00:00"));
        Assert.Equal(1, Due("2026-10-27 00:00:00"));
    }

    [Fact]
    public void OtherTriggersAreIgnoredAndDeletedTasksLoseTheirState()
    {
        Only(Rule());
        _states["任务"] = new(Wallpaper: @"C:\a.jpg");
        _states["删掉的"] = new(Wallpaper: @"C:\b.jpg");
        Assert.Equal(0, Due("2026-10-30 00:00:00"));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"任务":{"wallpaper":"C:\\a.jpg"}}"""), JsonNode.Parse(_settings.HomeCardTaskState.Value.Text)));
    }

    // ---- 壁纸 ----

    [Fact]
    public void RotationGoesTheSameWayAsPro5()
    {
        foreach (var o in Answers["rotations"]!.AsArray())
        {
            var gone = o!["gone"]!.AsArray().Select(n => (string)n!).ToHashSet();
            var plan = new WallpaperPlan(true, "", new(o["rotation"]!.AsArray().Select(n => (string)n!)));
            Assert.Equal((string?)o["next"], plan.Next((string)o["current"]!, (string)o["successor"]!, p => !gone.Contains(p)));
        }
    }

    [Theory]
    [InlineData("b.jpg", "a.jpg d.jpg c.jpg", "c.jpg")]
    [InlineData("b.jpg", "a.jpg d.jpg", "d.jpg")]
    [InlineData("d.jpg", "a.jpg", null)]
    [InlineData("b.jpg", "a.jpg b.jpg c.jpg d.jpg", null)]
    [InlineData("", "a.jpg", null)]
    public void TheImageAfterTheRemovedCurrentOneComesNext(string current, string left, string? next) =>
        Assert.Equal(next, new WallpaperPlan(true, "", new(["a.jpg", "b.jpg", "c.jpg", "d.jpg"])).SuccessorIn(left.Split(' '), current));

    [Fact]
    public void FolderImportIsRecursiveNaturallySortedAndSkipsHiddenFolders()
    {
        foreach (var name in new[] { "10.jpg", "2.JPG", "notes.txt", "sub/1.png", "sub/deeper/3.bmp", ".hidden/4.jpg", ".5.jpg", "第2课/1.jpg", "第10课/1.jpg" })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_temporary.File(name))!);
            File.WriteAllText(_temporary.File(name), "x");
        }
        Assert.Equal(["2.JPG", "10.jpg", "sub/1.png", "sub/deeper/3.bmp", "第2课/1.jpg", "第10课/1.jpg"],
            WallpaperPlan.Scan(_temporary.Path, default).Select(p => Path.GetRelativePath(_temporary.Path, p).Replace('\\', '/')));
    }

    [Fact]
    public async Task RotationSetsTheNextImageAndRemembersIt()
    {
        var pictures = new[] { "a.jpg", "b.jpg" }.Select(_temporary.File).ToList();
        foreach (var picture in pictures) File.WriteAllText(picture, "x");
        Only(Rule() with { Mode = TaskMode.Wallpaper, Wallpaper = new(true, "", new(pictures)) });
        await _runner.Run(_tasks.All[0]);
        Assert.Equal(pictures[0], _states["任务"].Wallpaper);

        _wallpaperProblem = "Windows 没能换上壁纸";
        await _runner.Run(_tasks.All[0]);
        Assert.Equal(pictures[0], _states["任务"].Wallpaper); // 没换成，下次还从这张往后
        Assert.Equal(["壁纸a.jpg", "壁纸b.jpg"], _did);
        Assert.Equal(["任务：Windows 没能换上壁纸"], _failures);
    }

    [Fact]
    public async Task ReplacingTheRemovedCurrentOneUsesUpItsSuccessor()
    {
        var pictures = new[] { "a.jpg", "c.jpg" }.Select(_temporary.File).ToList();
        foreach (var picture in pictures) File.WriteAllText(picture, "x");
        Only(Rule() with { Mode = TaskMode.Wallpaper, Wallpaper = new(true, "", new(pictures)) });
        _states["任务"] = new(Wallpaper: "b.jpg", WallpaperNext: pictures[1]);
        await _runner.Run(_tasks.All[0]);
        Assert.Equal(new TaskState(Wallpaper: pictures[1]), _states["任务"]);
    }

    [Fact]
    public async Task ImagesThatAreGoneAreReportedNotSet()
    {
        var gone = _temporary.File("gone.jpg");
        foreach (var plan in new WallpaperPlan[] { new(false, gone, new([])), new(true, "", new([gone])), new(false, "", new([])), new(true, "", new([])) })
            await _runner.Run(Rule() with { Mode = TaskMode.Wallpaper, Wallpaper = plan });
        Assert.Empty(_did);
        Assert.Equal([$"任务：找不到壁纸图片 {gone}", "任务：轮换列表里的图片都找不到了", "任务：没有选择壁纸图片", "任务：轮换列表里没有图片"], _failures);
    }

    // ---- 执行 ----

    [Fact]
    public async Task CardsAreOpenedAndClosedByTheirKey()
    {
        await _runner.Run(Rule() with { TargetKey = "全屏投送" });
        await _runner.Run(Rule() with { TargetKey = "考试倒计时", Closes = true });
        await _runner.Run(Rule() with { TargetKey = "没有的卡片" });
        await _runner.Run(Rule() with { TargetKey = "自动任务" });
        Assert.Equal(["打开全屏投送", "关闭考试倒计时", "打开没有的卡片"], _did);
        Assert.Equal(["任务：目标主页卡片不存在，或同一自定义卡片仍在运行。", "任务：不能把自动任务自身设为目标卡片。"], _failures);
    }

    [Fact]
    public async Task SoftwareEventsRunOnlyMatchingEnabledTasks()
    {
        HomeCardTask On(string name, SoftwareEvent what) => Rule(name) with { Trigger = TaskTrigger.Software, Event = what, TargetKey = name };
        _tasks.Add(On("关着的", SoftwareEvent.Start) with { Enabled = false });
        _tasks.Add(On("静默", SoftwareEvent.SilentStart));
        _tasks.Add(On("启动", SoftwareEvent.Start));
        _tasks.Add(Rule("定时") with { TargetKey = "定时" });
        await _runner.Happened(SoftwareEvent.Start);
        Assert.Equal(["打开启动"], _did);
        _tasks.Enabled.Value = false;
        await _runner.Happened(SoftwareEvent.SilentStart);
        Assert.Equal(["打开启动"], _did);
    }

    [Fact]
    public async Task QuittingWaitsForTheCardsItStarted()
    {
        var card = new TaskCompletionSource();
        _cardWork = card.Task;
        Only(Rule() with { Trigger = TaskTrigger.Software, Event = SoftwareEvent.Quit, Mode = TaskMode.Card, TargetKey = "custom:write" });
        var work = _runner.Happened(SoftwareEvent.Quit);
        Assert.Equal(["打开custom:write"], _did);
        Assert.False(work.IsCompleted);
        card.SetResult();
        await work;
        Assert.Empty(_failures);
    }

    [Fact]
    public void CardsWithTheSameTitleAreToldApart()
    {
        HomeCard Card(string key, HomeCardSource source, string title) => new(key, source, title, "", new(IconLibrary.Fallback));
        var labels = HomeCardTask.Targets(
        [
            Card("全屏投送", HomeCardSource.Default, "全屏投送"), Card("自动任务", HomeCardSource.Default, "自动任务"),
            Card("custom:a", HomeCardSource.Custom, "课表"), Card("custom:b", HomeCardSource.Custom, "课表"), Card("app:c", HomeCardSource.Application, "课表"), Card("custom:d", HomeCardSource.Custom, " "),
        ]).Select(t => t.Label);
        Assert.Equal(["全屏投送", "课表（自定义 1）", "课表（自定义 2）", "课表（应用）", "custom:d（自定义）"], labels);
    }

    [Fact]
    public void OnlyAnExistingExeNobodyElseGuardsCanBeGuarded()
    {
        var guarded = Rule() with { Trigger = TaskTrigger.Guard, Program = new(@"C:\工具\Clock.exe", "", "") };
        string? Problem(string path, params HomeCardTask[] others) => new GuardedProgram(path, "", "").Problem(others, file => !file.Contains("没有"));
        Assert.Equal("请选择要守护的程序", Problem(""));
        Assert.StartsWith("只能守护 .exe 程序", Problem(@"C:\桌面\时钟.lnk"));
        Assert.Equal("程序文件不存在", Problem(@"C:\没有.exe"));
        Assert.Equal("已有守护这个程序的自动任务", Problem("c:/工具/clock.EXE", guarded));
        Assert.Null(Problem(@"C:\工具\Clock.exe", guarded with { Trigger = TaskTrigger.Time }));
        Assert.Null(Problem(@"C:\工具\别的.exe", guarded));
    }

    [Fact]
    public async Task ARunningTaskIsNotStartedTwiceAndReadsItsLatestActions()
    {
        var going = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        _execute = async _ =>
        {
            started.TrySetResult();
            await going.Task;
            return null;
        };
        HomeAction Step(string id) => new(id, ActionKind.Path) { Target = id };
        Only(Rule() with { Mode = TaskMode.Actions, Actions = new([Step("一"), Step("二")]) });
        var running = _runner.Run(_tasks.All[0]);
        await started.Task;
        await _runner.Run(_tasks.All[0]);
        _tasks.Replace(0, _tasks.All[0] with { Actions = new([Step("一"), Step("三")]) });
        going.SetResult();
        await running;
        Assert.Equal(["一", "三"], _did);
        Assert.Empty(_failures);
    }

    [Fact]
    public async Task FailedStepsAreReportedTogether()
    {
        _execute = action => Task.FromResult<string?>(action.Target == "好" ? null : "坏了");
        Only(Rule() with { Mode = TaskMode.Actions, Actions = new(new[] { "甲", "好", "乙" }.Select(t => new HomeAction(t, ActionKind.Path) { Target = t })) });
        await _runner.Run(_tasks.All[0]);
        await _runner.Run(Rule("空的") with { Mode = TaskMode.Actions });
        Assert.Equal(["任务：打开文件或文件夹：坏了；打开文件或文件夹：坏了", "空的：自定义任务没有可执行动作。"], _failures);
    }

    // ---- 卡片上的一句话 ----

    [Fact]
    public void SummariesSayWhenAndWhat()
    {
        var now = Moment("2026-10-27 09:30:00");
        string Say(HomeCardTask task, string current = "", GuardStop? stop = null) => task.Describe(now, current, key => key == "全屏投送", stop);
        Assert.Equal("触发时间：00:00:00 · 关闭全屏投送", Say(Rule() with { TargetKey = "全屏投送", TargetTitle = "全屏投送", Closes = true }));
        Assert.Equal("电教猫关闭时 · 课程表（已失效）", Say(Rule() with { Trigger = TaskTrigger.Software, Event = SoftwareEvent.Quit, TargetKey = "custom:x", TargetTitle = "课程表" }));
        Assert.Equal("触发时间：00:00:00 · 自定义动作：1 个", Say(Rule() with { Mode = TaskMode.Actions, Actions = new([new("a", ActionKind.Delay)]) }));
        Assert.Equal("进程守护 · App.exe", Say(Rule() with { Trigger = TaskTrigger.Guard, Program = new(@"C:\Class\App.exe", "", "") }));
        Assert.Equal("进程守护 · 未选择程序（已停止：反复退出）", Say(Rule() with { Trigger = TaskTrigger.Guard }, stop: GuardStop.RepeatedExit));

        var rotating = Every(2, IntervalUnit.Hour, "2026-10-26 08:00:00") with { Mode = TaskMode.Wallpaper, Wallpaper = new(true, "", new([@"C:\壁纸\山.jpg", @"C:\壁纸\海边.jpg"])) };
        Assert.Equal("每 2 小时 · 下次 今天 10:00 · 轮换 · 尚未执行", Say(rotating));
        Assert.Equal("每 2 小时 · 下次 今天 10:00 · 轮换 2/2 · 海边.jpg", Say(rotating, @"c:\壁纸\海边.jpg"));
        Assert.Equal("每 2 小时 · 下次 今天 10:00 · 轮换 · 删了的.jpg", Say(rotating, @"C:\壁纸\删了的.jpg"));
        Assert.Equal("2 张 · 当前 海边.jpg", rotating.Wallpaper.DescribeRotation(@"C:\壁纸\海边.jpg"));
        Assert.Equal("每 1 天 · 下次 明天 00:00", new Interval(1, IntervalUnit.Day, Moment("2026-10-26 00:00:00")).Describe(now));
        Assert.Equal("每 45 分钟 · 下次 11月1日 07:30:05", new Interval(45, IntervalUnit.Minute, Moment("2026-11-01 07:30:05")).Describe(now));
    }
}
