using DJCat.Core.Schedule;

namespace DJCat.Core.Tests;

public sealed class ProcessGuardTests : IGuardHost
{
    private const string App = @"C:\Class\ClassApp.exe";

    private readonly FakeTime _time = new(new(2026, 10, 26, 8, 0, 0, TimeSpan.FromHours(8)));
    private readonly HashSet<string> _running = [];
    private readonly List<string> _launched = [], _stops = [];
    private readonly ProcessGuard _guard;
    private bool _keepsRunning = true, _listingFails, _busy;
    private GuardStop? _problem;
    private Action _launching = () => { };

    public ProcessGuardTests()
    {
        _guard = new(this, _time, program => _busy && WindowsPath.IsUnder(program.Path, @"D:\应用"));
        _guard.Stopped += (id, stop) => _stops.Add($"{id}：{stop.Label}");
    }

    IReadOnlySet<string>? IGuardHost.Running() => _listingFails ? null : _running.Select(WindowsPath.Key).ToHashSet();
    string IGuardHost.Identify(string program) => WindowsPath.Key(program);

    GuardStop? IGuardHost.Launch(GuardedProgram program)
    {
        _launching();
        _launched.Add(program.Path);
        if (_problem is null && _keepsRunning) _running.Add(program.Path);
        return _problem;
    }

    private static HomeCardTask Rule(string id = "一", string program = App, bool enabled = true) =>
        HomeCardTask.New(default) with { Id = id, Trigger = TaskTrigger.Guard, Program = new(program, "", ""), Enabled = enabled };

    private void Follow(params HomeCardTask[] rules) => _guard.Follow(rules, true);

    private void Check(int times = 1)
    {
        for (var i = 0; i < times; i++)
        {
            _guard.Check();
            _time.Pass(ProcessGuard.Every);
        }
    }

    [Fact]
    public void OpensOnlyAfterTwoChecksInARowWithoutTheProgram()
    {
        Follow(Rule());
        Check();
        Assert.Empty(_launched);
        Check();
        Assert.Equal([App], _launched);
    }

    [Fact]
    public void OneMissedCheckDuringASelfRestartOpensNothing()
    {
        Follow(Rule());
        for (var i = 0; i < 4; i++)
        {
            _running.Add(@"c:\class\CLASSAPP.EXE");
            Check();
            _running.Clear();
            Check();
        }
        Assert.Empty(_launched);
    }

    [Fact]
    public void TheSameNameInAnotherFolderDoesNotCount()
    {
        _running.Add(@"D:\Copy\ClassApp.exe");
        Follow(Rule());
        Check(2);
        Assert.Equal([App], _launched);
    }

    [Fact]
    public void AfterASilentStartItOnlyWatchesForAMinute()
    {
        Follow(Rule());
        _guard.Hold(ProcessGuard.StartupHold);
        Check(20);
        Assert.Empty(_launched);
        Check();
        Assert.Equal([App], _launched);
    }

    [Fact]
    public void AProgramThatStartsByItselfDuringTheHoldIsNeverOpened()
    {
        Follow(Rule());
        _guard.Hold(ProcessGuard.StartupHold);
        Check(10);
        _running.Add(App);
        Check(20);
        Assert.Empty(_launched);
    }

    [Fact]
    public void GivesUpAfterSixQuickExitsInARow()
    {
        _keepsRunning = false;
        Follow(Rule());
        Check(14);
        Assert.Equal(["一：反复退出"], _stops);
        Assert.Equal(6, _launched.Count);
        Assert.Equal(GuardStop.RepeatedExit, _guard.StopOf("一"));
        Check(10);
        Assert.Equal(6, _launched.Count);
        Assert.Single(_stops);
    }

    [Fact]
    public void LastingThirtySecondsStartsTheCountAgain()
    {
        Follow(Rule());
        for (var i = 0; i < 8; i++)
        {
            Check(13);
            _running.Clear();
        }
        Assert.Equal(8, _launched.Count);
        Assert.Empty(_stops);
    }

    [Fact]
    public void FailingToOpenStopsAtOnce()
    {
        foreach (var problem in new[] { GuardStop.Missing, GuardStop.NeedsElevation, GuardStop.Unstartable("拒绝访问。") })
        {
            _launched.Clear();
            _stops.Clear();
            _problem = problem;
            Follow(Rule(problem.Label));
            Check(10);
            Assert.Equal([App], _launched);
            Assert.Equal([$"{problem.Label}：{problem.Label}"], _stops);
            Assert.Equal(problem, _guard.StopOf(problem.Label));
        }
    }

    [Fact]
    public void OnlyEnabledGuardRulesUnderAnEnabledMasterSwitchCount()
    {
        foreach (var (rule, enabled) in new[] { (Rule(enabled: false), true), (Rule(), false), (Rule() with { Trigger = TaskTrigger.Time }, true), (Rule(program: ""), true) })
        {
            _guard.Follow([rule], enabled);
            Check(4);
            Assert.Empty(_launched);
        }
    }

    [Fact]
    public void AStoppedRuleStaysStoppedUntilTurnedOffAndOn()
    {
        _problem = GuardStop.Missing;
        Follow(Rule());
        Check(2);
        Follow(Rule() with { Name = "改了名字" });
        Assert.Equal(GuardStop.Missing, _guard.StopOf("一"));
        Follow(Rule(enabled: false));
        Assert.Equal(GuardStop.Missing, _guard.StopOf("一"));
        Follow(Rule());
        Assert.Null(_guard.StopOf("一"));
        _problem = null;
        Check(2);
        Assert.Equal([App, App], _launched);
    }

    [Fact]
    public void TheMasterSwitchOffAndOnAlsoGuardsAgain()
    {
        _problem = GuardStop.Missing;
        Follow(Rule());
        Check(2);
        _guard.Follow([Rule()], false);
        Assert.Equal(GuardStop.Missing, _guard.StopOf("一"));
        Follow(Rule());
        Assert.Null(_guard.StopOf("一"));
    }

    [Fact]
    public void DeletedAndChangedRulesLeaveNoStopBehind()
    {
        _problem = GuardStop.Missing;
        Follow(Rule());
        Check(2);
        Follow(Rule(program: @"C:\Class\Other.exe"));
        Assert.Null(_guard.StopOf("一"));
        Check(2);
        Assert.Equal([App, @"C:\Class\Other.exe"], _launched);
        Follow();
        Assert.Null(_guard.StopOf("一"));
    }

    [Fact]
    public void ASecondRuleForTheSameProgramIsIgnored()
    {
        Follow(Rule(), Rule("二", "c:/class/classapp.exe"));
        Check(2);
        Assert.Equal([App], _launched);
    }

    [Fact]
    public void ProgramsBeingMovedWait()
    {
        const string moving = @"D:\应用\Tool\tool.exe", other = @"E:\school\other.exe";
        Follow(Rule(program: moving), Rule("二", other));
        _busy = true;
        Check(4);
        Assert.Equal([other], _launched);
        _busy = false;
        Check();
        Assert.Equal([other, moving], _launched);
    }

    [Fact]
    public void ARoundWhoseListFailsIsSkipped()
    {
        _running.Add(App);
        Follow(Rule());
        _listingFails = true;
        Check(4);
        _listingFails = false;
        Check();
        Assert.Empty(_launched);
    }

    [Fact]
    public async Task ShutdownWaitsForALaunchUnderWay()
    {
        using ManualResetEventSlim launching = new(), release = new();
        _launching = () =>
        {
            launching.Set();
            release.Wait(5000);
        };
        Follow(Rule());
        _guard.Check();
        var checking = Task.Run(_guard.Check);
        Assert.True(launching.Wait(5000));
        var stopping = Task.Run(_guard.Shutdown);
        Assert.NotSame(stopping, await Task.WhenAny(stopping, Task.Delay(200)));
        release.Set();
        await Task.WhenAll(stopping, checking).WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void ShutdownEndsGuardingForGood()
    {
        Follow(Rule());
        Check();
        _guard.Shutdown();
        Check(4);
        Follow(Rule("后来的"));
        Check(4);
        Assert.Empty(_launched);
    }
}
