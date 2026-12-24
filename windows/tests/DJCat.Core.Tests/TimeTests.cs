using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using DJCat.Core.Settings;
using DJCat.Core.Time;

namespace DJCat.Core.Tests;

public sealed class ClockTests : IDisposable
{
    private static readonly DateTime Friday = new(2026, 10, 23), Monday = new(2026, 10, 26), Thursday = new(2026, 10, 29);

    private readonly TemporaryFolder _folder = new();
    private readonly SettingsFile _file;
    private readonly TimeSettings _settings;
    private readonly FakeTime _time = new(new(2026, 10, 23, 0, 0, 0, TimeSpan.Zero)); // 北京时间 8:00

    public ClockTests()
    {
        _file = new SettingsFile(_folder.File("UserConfig.json"));
        _settings = new AppSettings(_file, isWindows11: true).Time;
    }

    public void Dispose()
    {
        _file.Dispose();
        _folder.Dispose();
    }

    private Clock NewClock() => new(_settings, _time);

    /// <summary>周五填了 -3 秒，每天再偏 -0.5 秒。</summary>
    private Clock DriftingClock()
    {
        _settings.OffsetEnabled.Value = _settings.DailyDriftEnabled.Value = true;
        (_settings.Offset.Value, _settings.DailyDrift.Value, _settings.OffsetDate.Value) = (-3, -0.5, "2026-10-23");
        return NewClock();
    }

    private void Today(DateTime day) => _time.Utc = new(day.AddHours(8), TimeSpan.FromHours(8));

    private double BellOffset(Clock clock, DateTime day) => (clock.BellTime(day.AddHours(8)) - day.AddHours(8)).TotalSeconds;

    [Fact]
    public void IsSystemTimeUntilTheFirstSync()
    {
        var clock = NewClock();
        Assert.Equal(Friday.AddHours(8), clock.Now);
        _time.Utc += TimeSpan.FromHours(1);
        Assert.Equal(Friday.AddHours(9), clock.Now);
        Assert.Null(clock.Deviation);
    }

    [Fact]
    public void FollowsTheCounterEvenWhenTheWindowsClockIsChanged()
    {
        var clock = NewClock();
        clock.Calibrate(_time.Utc + TimeSpan.FromSeconds(2.4), _time.GetTimestamp());
        Assert.Equal(TimeSpan.FromSeconds(2.4), clock.Deviation);

        _time.Pass(TimeSpan.FromSeconds(10));
        _time.Utc += TimeSpan.FromHours(1);
        Assert.Equal(Friday.AddHours(8) + TimeSpan.FromSeconds(12.4), clock.Now);
        Assert.Equal(Friday.AddHours(9).AddSeconds(10), clock.SystemNow);
    }

    [Fact]
    public void ForgettingTheSyncGoesBackToSystemTime()
    {
        var clock = NewClock();
        clock.Calibrate(_time.Utc + TimeSpan.FromSeconds(2.4), _time.GetTimestamp());
        clock.Forget();
        Assert.Equal(Friday.AddHours(8), clock.Now);
        Assert.Null(clock.Deviation);
    }

    [Fact]
    public void OffsetsMatchProFive()
    {
        foreach (var row in Golden.Load("time")["offsets"]!.AsArray())
        {
            T Of<T>(string name) => row![name]!.GetValue<T>();
            (_settings.OffsetEnabled.Value, _settings.DailyDriftEnabled.Value) = (Of<bool>("enabled"), Of<bool>("drifting"));
            (_settings.Offset.Value, _settings.DailyDrift.Value, _settings.OffsetDate.Value) = (Of<double>("offset"), Of<double>("drift"), Of<string>("start"));
            var (clock, day) = (NewClock(), DateTime.Parse(Of<string>("day")));
            Assert.Equal((Of<double>("shown"), Of<double>("used")), (clock.OffsetOn(day), Math.Round(BellOffset(clock, day), 6)));
        }
    }

    [Fact]
    public void WaitsUntilJustAfterTheNearestSecond()
    {
        foreach (var row in Golden.Load("time")["waits"]!.AsArray())
            Assert.Equal(row!["wait"]!.GetValue<int>(), Clock.UntilNextSecond([.. row["micros"]!.AsArray().Select(m => Friday.AddMicroseconds(m!.GetValue<int>()))]).TotalMilliseconds);
    }

    [Fact]
    public void ExemptKindsUseCalibratedTime()
    {
        _settings.OffsetEnabled.Value = true;
        _settings.Offset.Value = -3;
        _settings.OffsetExemptions.Value = new(["shutdown"]);
        var (clock, calibrated) = (NewClock(), Friday.AddSeconds(3));

        Assert.Equal(Friday, clock.ScheduledTaskTime(ScheduledTaskKind.Broadcast, calibrated));
        Assert.Equal(Friday, clock.ScheduledTaskTime(ScheduledTaskKind.HomeCard, calibrated));
        Assert.Equal(calibrated, clock.ScheduledTaskTime(ScheduledTaskKind.Shutdown, calibrated));
        Assert.Equal(clock.Now.AddSeconds(-3), clock.ScheduledTaskNow(ScheduledTaskKind.Broadcast));
    }

    [Theory]
    [InlineData(-2, -3.5)]
    [InlineData(-3, -4.5)] // 填回原数也从今天重新算起
    public void EditingTheOffsetStartsCountingFromToday(double entered, double onThursday)
    {
        var clock = DriftingClock();
        Today(Monday);
        Assert.Equal(-4.5, clock.OffsetOn(Monday));

        clock.SetOffset(entered);
        Assert.Equal("2026-10-26", _settings.OffsetDate.Value);
        Assert.Equal((entered, onThursday), (clock.OffsetOn(Monday), clock.OffsetOn(Thursday)));
    }

    [Fact]
    public void TurningDailyDriftOffFreezesTheValueReachedSoFar()
    {
        var clock = DriftingClock();
        Today(Monday);
        _settings.DailyDriftEnabled.Value = false;
        Assert.Equal(-4.5, clock.OffsetOn(Thursday));

        Today(Thursday);
        _settings.DailyDriftEnabled.Value = true;
        Assert.Equal((-4.5, -5), (clock.OffsetOn(Thursday), clock.OffsetOn(Thursday.AddDays(1))));
    }

    [Fact]
    public void DaysWithTheOffsetOffDoNotCount()
    {
        var clock = DriftingClock();
        Today(Monday);
        _settings.OffsetEnabled.Value = false;
        Assert.Equal((0, -4.5), (BellOffset(clock, Thursday), clock.OffsetOn(Thursday)));

        Today(Thursday);
        _settings.OffsetEnabled.Value = true;
        Assert.Equal(-4.5, BellOffset(clock, Thursday));
    }

    [Fact]
    public void ChangingTheDailyAmountDoesNotRewriteThePast()
    {
        var clock = DriftingClock();
        Today(Monday);
        _settings.DailyDrift.Value = 1;
        Assert.Equal((-4.5, -1.5), (clock.OffsetOn(Monday), clock.OffsetOn(Thursday)));
    }
}

/// <summary>对着本机回环上的假服务器收发。</summary>
public class NtpTests
{
    private static readonly DateTimeOffset ServerTime = DateTimeOffset.FromUnixTimeMilliseconds(1_792_000_000_250);

    private static byte[] Reply(byte[] request, DateTimeOffset time, int leap = 0, byte stratum = 2, int mode = 4, bool stale = false)
    {
        var packet = new byte[48];
        (packet[0], packet[1]) = ((byte)(leap << 6 | 4 << 3 | mode), stratum);
        if (!stale) request.AsSpan(40, 8).CopyTo(packet.AsSpan(24));
        var ticks = (time - new DateTimeOffset(1900, 1, 1, 0, 0, 0, TimeSpan.Zero)).Ticks;
        foreach (var at in (int[])[32, 40])
        {
            BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(at), (uint)(ticks / TimeSpan.TicksPerSecond));
            BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(at + 4), (uint)((ticks % TimeSpan.TicksPerSecond << 32) / TimeSpan.TicksPerSecond));
        }
        return packet;
    }

    /// <summary>起一个服务器，对第几问（从 0 数）回 <paramref name="answer"/> 给的那些包，再去问它。</summary>
    private static NtpAnswer Ask(Func<int, byte[], IEnumerable<byte[]>> answer, double[] readings, int samples = 1, int timeout = 10_000)
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var serving = Task.Factory.StartNew(() => // 自己一个线程：线程池忙的时候排不上，问的那头就等到超时了
        {
            for (var i = 0; ; i++)
            {
                IPEndPoint? from = null;
                var request = server.Receive(ref from);
                foreach (var packet in answer(i, request)) server.Send(packet, from);
            }
        }, TaskCreationOptions.LongRunning);
        var time = new FakeTime(ServerTime);
        foreach (var reading in readings) time.Readings.Enqueue(reading);
        try { return Ntp.Ask("127.0.0.1", time, ((IPEndPoint)server.Client.LocalEndPoint!).Port, samples, timeout); }
        finally
        {
            server.Close();
            serving.ContinueWith(t => t.Exception, TaskScheduler.Default).Wait();
        }
    }

    [Fact]
    public void StandardTimeIsTheReplyPlusHalfTheRoundTrip()
    {
        var answer = Ask((_, request) => [Reply(request, ServerTime)], [100, 100.2]);
        Assert.Equal(ServerTime.AddSeconds(0.1), answer.Time, TimeSpan.FromMicroseconds(5));
        Assert.Equal((TimeSpan.FromSeconds(100.2).Ticks, TimeSpan.FromSeconds(0.2)), (answer.Timestamp, answer.RoundTrip));
    }

    [Fact]
    public void KeepsTheSampleWithTheShortestRoundTrip()
    {
        var answer = Ask((i, request) => [Reply(request, ServerTime.AddSeconds(i))], [0, 0.5, 1, 1.1, 2, 2.3], samples: 3);
        Assert.Equal(ServerTime.AddSeconds(1.05), answer.Time, TimeSpan.FromMicroseconds(5));
        Assert.Equal(TimeSpan.FromSeconds(1.1).Ticks, answer.Timestamp);
    }

    [Fact]
    public void UnderstandsTheEraAfter2036()
    {
        var later = new DateTimeOffset(2040, 1, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(later, Ask((_, request) => [Reply(request, later)], [0, 0]).Time);
    }

    [Fact]
    public void RefusesRepliesThatDoNotAnswerThisRequest()
    {
        Assert.Equal("127.0.0.1 自己还没有对准标准时间", Refused(request => Reply(request, ServerTime, leap: 3)));
        Assert.Equal("127.0.0.1 自己还没有对准标准时间", Refused(request => Reply(request, ServerTime, stratum: 0)));
        Assert.Equal("127.0.0.1 的回应无效", Refused(request => Reply(request, ServerTime, mode: 3)));
        Assert.Equal("连不上 127.0.0.1", Refused(request => Reply(request, ServerTime, stale: true), timeout: 300));

        static string Refused(Func<byte[], byte[]> reply, int timeout = 5000) =>
            Assert.Throws<NtpException>(() => Ask((_, request) => [reply(request)], [0, 0.1], timeout: timeout)).Message;
    }

    [Fact]
    public void StrayPacketsDoNotStretchTheWait()
    {
        // 一问换来一串不相干的包，每 50 毫秒一个，持续 2 秒。
        static IEnumerable<byte[]> Flood(byte[] request)
        {
            for (var i = 0; i < 40; i++)
            {
                yield return Reply(request, ServerTime, stale: true);
                Thread.Sleep(50);
            }
        }
        var waited = Stopwatch.StartNew();
        Assert.Throws<NtpException>(() => Ask((_, request) => Flood(request), [0, 0.1], timeout: 300));
        Assert.InRange(waited.Elapsed, TimeSpan.FromSeconds(0.25), TimeSpan.FromSeconds(1.5));
    }

    [Fact]
    public void ASilentServerIsNamed() => Assert.Contains("127.0.0.1", Assert.Throws<NtpException>(() => Ask((_, _) => [], [0, 0.1], timeout: 200)).Message);

    [Fact]
    public void SaysWhatIsWrongWithTheAddress()
    {
        Assert.Equal("没有填写时间服务器", Assert.Throws<NtpException>(() => Ntp.Ask("", TimeProvider.System)).Message);
        Assert.StartsWith("找不到 ", Assert.Throws<NtpException>(() => Ntp.Ask(new string('a', 300), TimeProvider.System)).Message);
    }
}

public sealed class TimeSyncTests : IDisposable
{
    private static readonly DateTimeOffset ServerTime = new(2026, 10, 23, 0, 0, 0, TimeSpan.Zero); // 北京时间 8:00

    private readonly TemporaryFolder _folder = new();
    private readonly SettingsFile _file;
    private readonly TimeSettings _settings;
    private readonly FakeTime _time = new(ServerTime - TimeSpan.FromSeconds(2.4));
    private readonly List<string> _asked = [];
    private readonly List<TimeSyncState> _states = [];
    private readonly Clock _clock;
    private readonly TimeSync _sync;
    private Func<Task<NtpAnswer>> _answer;

    public TimeSyncTests()
    {
        _file = new SettingsFile(_folder.File("UserConfig.json"));
        _settings = new AppSettings(_file, isWindows11: true).Time;
        _clock = new Clock(_settings, _time);
        _answer = () => Task.FromResult(new NtpAnswer(_time.Utc + TimeSpan.FromSeconds(2.4), _time.GetTimestamp(), TimeSpan.FromMilliseconds(20)));
        _sync = new TimeSync(_settings, _clock, _time, host =>
        {
            _asked.Add(host);
            return _answer();
        });
        _sync.StateChanged += () => _states.Add(_sync.State);
    }

    public void Dispose()
    {
        _sync.Stop();
        _file.Dispose();
        _folder.Dispose();
    }

    private void Start()
    {
        SynchronizationContext.SetSynchronizationContext(null); // 定时器一响就在这个线程上接着做；xUnit 给测试方法套的那一层会一直等 async void 做完
        _sync.Start();
    }

    [Fact]
    public void StartingAsksTheChosenServerAndCalibratesTheClock()
    {
        Start();
        Assert.Equal(["ntp.aliyun.com"], _asked);
        Assert.Equal(new DateTime(2026, 10, 23, 8, 0, 0), _clock.Now);
        Assert.Equal([new(Syncing: true), new(SyncedAt: _clock.Now, Deviation: TimeSpan.FromSeconds(2.4))], _states);
    }

    [Fact]
    public void FailureKeepsTheLastSuccessfulSync()
    {
        Start();
        var synced = _sync.State;
        _answer = () => Task.FromException<NtpAnswer>(new NtpException("连不上 ntp.aliyun.com"));
        _sync.Sync();
        Assert.NotNull(_clock.Deviation);
        Assert.Equal(synced with { Error = "连不上 ntp.aliyun.com" }, _sync.State);

        _answer = () => Task.FromException<NtpAnswer>(new InvalidOperationException("没想到的"));
        _sync.Sync();
        Assert.Equal(synced with { Error = "同步出错：没想到的" }, _sync.State);
    }

    [Fact]
    public void TurningItOffGoesBackToSystemTime()
    {
        Start();
        _settings.SyncEnabled.Value = false;
        Assert.Equal((null, new TimeSyncState()), (_clock.Deviation, _sync.State));

        _sync.Sync();
        _time.Pass(TimeSpan.FromHours(2));
        Assert.Single(_asked);
        _settings.SyncEnabled.Value = true;
        Assert.Equal(2, _asked.Count);
    }

    [Fact]
    public void AnAnswerArrivingAfterItWasTurnedOffIsDropped()
    {
        var answer = new TaskCompletionSource<NtpAnswer>();
        _answer = () => answer.Task;
        Start();
        _settings.SyncEnabled.Value = false;
        answer.SetResult(new(ServerTime, 0, TimeSpan.Zero));
        Assert.Equal((null, new TimeSyncState()), (_clock.Deviation, _sync.State));
    }

    [Fact]
    public void AskingWhileItIsAskingAsksOnceMoreAfterwards()
    {
        var answer = new TaskCompletionSource<NtpAnswer>();
        _answer = () => answer.Task;
        Start();
        _sync.Sync();
        _sync.Sync();
        Assert.Single(_asked);
        answer.SetResult(new(ServerTime, 0, TimeSpan.Zero));
        Assert.Equal(2, _asked.Count);
    }

    [Fact]
    public void SyncsAgainWhenSomeoneChangesTheWindowsClock()
    {
        Start();
        _time.Pass(TimeSpan.FromSeconds(5));
        Assert.Single(_asked);

        _time.Utc += TimeSpan.FromHours(1);
        _time.Pass(TimeSpan.FromSeconds(5));
        Assert.Equal(2, _asked.Count);
    }

    [Fact]
    public void SyncsAgainAfterSleep()
    {
        Start();
        _time.Pass(TimeSpan.FromMinutes(30));
        Assert.Equal(2, _asked.Count);
    }

    [Fact]
    public void SyncsEveryHour()
    {
        Start();
        for (var i = 0; i < 719; i++) _time.Pass(TimeSpan.FromSeconds(5));
        Assert.Single(_asked);
        _time.Pass(TimeSpan.FromSeconds(5));
        Assert.Equal(2, _asked.Count);
        for (var i = 0; i < 720; i++) _time.Pass(TimeSpan.FromSeconds(5));
        Assert.Equal(3, _asked.Count);
    }

    [Fact]
    public void ACustomServerIsAskedOnceTypingStops()
    {
        Start();
        _settings.Server.Value = TimeServer.Custom;
        _settings.CustomServer.Value = "ntp.exam";
        _time.Pass(TimeSpan.FromSeconds(0.5));
        _settings.CustomServer.Value = " ntp.example.test ";
        _time.Pass(TimeSpan.FromSeconds(0.5));
        Assert.Single(_asked);
        _time.Pass(TimeSpan.FromSeconds(0.5));
        Assert.Equal(["ntp.aliyun.com", "ntp.example.test"], _asked);
    }

    [Fact]
    public void DescribesItselfLikeProFive()
    {
        foreach (var row in Golden.Load("time")["states"]!.AsArray())
        {
            var synced = (string?)row!["synced"] is { } text ? DateTime.Parse(text) : (DateTime?)null;
            var state = new TimeSyncState((bool)row["syncing"]!, synced, TimeSpan.FromSeconds((double)row["deviation"]!), (string)row["error"]!);
            Assert.Equal((string)row["text"]!, state.Describe(new(2026, 10, 23, 8, 0, 9)));
        }
    }
}
