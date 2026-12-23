namespace DJCat.Core.Tests;

public sealed class MemoryReleaseTests
{
    private readonly MemoryRelease _memory;
    private TimeSpan? _next;
    private bool _canRelease = true, _showing;
    private int _releases, _trims;

    public MemoryReleaseTests() => _memory = new(() =>
    {
        _releases++;
        return _canRelease;
    }, () => _showing, () => _trims++, next => _next = next);

    private (int, int, TimeSpan?) Tick()
    {
        _memory.Tick();
        return (_releases, _trims, _next);
    }

    [Fact]
    public void TenMinutesInTheTrayClosesTheWindowThenTrimsOnce()
    {
        _memory.WindowChanged(false);
        Assert.Equal(MemoryRelease.AfterHidden, _next);
        Assert.Equal((1, 1, null), Tick());
    }

    [Fact]
    public void ShowingTheWindowAgainCancelsAndHidingStartsOver()
    {
        _memory.WindowChanged(false);
        _memory.WindowChanged(true);
        Assert.Null(_next);
        _memory.WindowChanged(false);
        Assert.Equal(MemoryRelease.AfterHidden, _next);
    }

    [Fact]
    public void AWindowThatMustStayIsTriedEveryMinute()
    {
        _canRelease = false;
        _memory.WindowChanged(false);
        Assert.Equal((1, 1, MemoryRelease.Retry), Tick());
        Assert.Equal((2, 1, MemoryRelease.Retry), Tick());
        _canRelease = true;
        Assert.Equal((3, 2, null), Tick());
    }

    [Fact]
    public void ADisplayWindowOnScreenPutsOffTheTrimButNotTheClosing()
    {
        _showing = true;
        _memory.WindowChanged(false);
        Assert.Equal((1, 0, MemoryRelease.Retry), Tick());
        _showing = false;
        Assert.Equal((2, 1, null), Tick());
    }

    [Fact]
    public void ASilentStartTrimsOnceAfterAMinuteUnlessTheWindowOpens()
    {
        _memory.StartedSilently();
        Assert.Equal(MemoryRelease.AfterSilentStart, _next);
        Assert.Equal((1, 1, null), Tick());
        _memory.StartedSilently();
        _memory.WindowChanged(true);
        Assert.Null(_next);
    }
}
