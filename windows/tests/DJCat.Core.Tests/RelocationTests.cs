using System.Net;
using DJCat.Core.AppStore;
using DJCat.Core.Diagnostics;
using DJCat.Core.Settings;
using DJCat.Core.Storage;

namespace DJCat.Core.Tests;

public sealed class RelocationTests : IDisposable, IMessages
{
    private readonly TemporaryFolder _temporary = new();
    private readonly SettingsFile _file;
    private readonly AppSettings _settings;
    private readonly DataFolder _data;
    private readonly FakeHost _host = new();
    private readonly InstallLocation _location;
    private readonly ApplicationStore _store;
    private readonly StoreSession _session;
    private readonly List<string> _notices = [];
    private readonly List<string> _questions = [];
    private readonly List<RelocationNotice> _toast = [];
    private Func<string, bool> _answer = _ => true;
    private Func<string, bool?> _grant = _ => throw new InvalidOperationException("不该要权限");
    private bool _sameVolume = true;
    private long _free = long.MaxValue;

    public RelocationTests()
    {
        _file = new(_temporary.File("UserConfig.json"));
        _settings = new(_file, true);
        _data = new(_temporary.File("app"), _temporary.File("data"), false);
        _location = new(_settings.AppStore, _data.Programs);
        _store = new(_location, _host, "x86_64");
        var http = new HttpClient(new FakeServer(_ => new(HttpStatusCode.NotFound)));
        _session = new(_store, _location, new(http, "https://api.test/"), new(_data.AppStoreCache, http, (_, _) => Task.FromResult(true)), _settings.HomePage.PinnedApplicationCards, _data.AppStoreDownloads, this);
        foreach (var (id, folder) in new[] { (1, "alpha"), (2, "beta") }) _store.Install(Packages.App(id: id, folder: folder), _temporary.Zip(content: folder), default);
        _host.Calls.Clear();
    }

    public void Dispose()
    {
        _session.Dispose();
        _file.Dispose();
        _temporary.Dispose();
    }

    void IMessages.Show(NoticeLevel level, string title, string text, int seconds) => _notices.Add($"{level} {title}：{text}");

    Task<bool> IMessages.Ask(string title, string text, string yes)
    {
        _questions.Add($"{title}：{text}");
        return Task.FromResult(_answer(title));
    }

    private RelocationSession Session()
    {
        var session = new RelocationSession(_location, _settings.AppStore, _file, _data, _session, _host, this, folder => _grant(folder)) { IsSameVolume = (_, _) => _sameVolume, FreeSpace = _ => _free };
        session.Noticed += _toast.Add;
        return session;
    }

    private string Target => _temporary.File("Elsewhere");

    private string[] Under(string folder) => Directory.Exists(folder) ? [.. Directory.EnumerateFileSystemEntries(folder).Select(e => Path.GetFileName(e)!).Order()] : [];

    private void AssertStillAtHome()
    {
        Assert.True(_location.IsStandard);
        Assert.Equal(["alpha", "beta"], Under(_data.Programs));
        Assert.Equal("alpha", File.ReadAllText(Path.Combine(_data.Programs, "alpha", "app.exe")));
        Assert.Empty(Under(Target));
        Assert.Equal(RelocationJournal.None, _settings.AppStore.Relocation.Value);
        Assert.Equal(LocationState.Idle, _location.State);
    }

    private void AssertMoved()
    {
        Assert.Equal(Target, _location.Folder);
        Assert.Equal(["alpha", "beta"], Under(Target));
        Assert.Equal("beta", File.ReadAllText(Path.Combine(Target, "beta", "app.exe")));
        Assert.DoesNotContain("alpha", Under(_data.Programs));
        Assert.Equal(RelocationJournal.None, _settings.AppStore.Relocation.Value);
        Assert.Equal(LocationState.Idle, _location.State);
        Assert.Equal(["alpha", "beta"], _session.Apps.Select(a => a.Installed!.InstallFolder).Order());
    }

    // ---- 整个流程 ----

    [Fact]
    public async Task ApplicationsMoveAfterConfirmingAndPathsInSettingsFollow()
    {
        var program = Path.Combine(_data.Programs, "alpha", "app.exe");
        _settings.Banner.ImagePath.Value = program;
        _host.Running.Add(Path.Combine(_data.Programs, "alpha"));
        await Session().Change(Target);
        AssertMoved();
        Assert.Contains("即将把 2 个应用迁移到", Assert.Single(_questions));
        Assert.Contains("会被强制关闭，未保存的内容会丢失：\n· Demo", _questions[0]);
        Assert.Contains("close Program", _host.Calls);
        Assert.Equal([RelocationStep.Moving, RelocationStep.Succeeded], _toast.Select(t => t.Step));
        Assert.Null(_toast[0].Percent);
        Assert.Equal(Path.Combine(Target, "alpha", "app.exe"), _settings.Banner.ImagePath.Value);
    }

    [Fact]
    public async Task AcrossVolumesTheFilesAreCopiedThenTheOldOnesDeleted()
    {
        _sameVolume = false;
        var stamp = new DateTime(2020, 1, 2, 3, 4, 6, DateTimeKind.Utc);
        var file = Path.Combine(_data.Programs, "alpha", "app.exe");
        File.SetLastWriteTimeUtc(file, stamp);
        File.SetAttributes(file, FileAttributes.ReadOnly);
        await Session().Change(Target);
        AssertMoved();
        Assert.Contains("（共 ", Assert.Single(_questions));
        Assert.Equal(0, _toast[0].Percent);
        Assert.StartsWith("已复制 0 B / ", _toast[0].Text);
        var copy = Path.Combine(Target, "alpha", "app.exe");
        Assert.Equal((stamp, true), (File.GetLastWriteTimeUtc(copy), File.GetAttributes(copy).HasFlag(FileAttributes.ReadOnly)));
        File.SetAttributes(copy, FileAttributes.Normal);
    }

    [Fact]
    public async Task ResetGoesBackToTheStandardLocation()
    {
        var session = Session();
        await session.Change(Target);
        await session.Change("");
        Assert.True(_location.IsStandard);
        Assert.Equal(["alpha", "beta"], Under(_data.Programs));
        Assert.Empty(Under(Target));
    }

    [Fact]
    public async Task WithoutApplicationsTheLocationJustChanges()
    {
        Directory.Delete(_data.Programs, true);
        await Session().Change(Target);
        Assert.Equal(Target, _location.Folder);
        Assert.Empty(_questions);
        Assert.Empty(_toast);
        Assert.StartsWith("Success 应用安装位置已更改", Assert.Single(_notices));
    }

    [Fact]
    public async Task DecliningKeepsEverythingAndClosesNothing()
    {
        _answer = _ => false;
        await Session().Change(Target);
        AssertStillAtHome();
        Assert.Empty(_host.Calls);
        Assert.Empty(_toast);
    }

    [Fact]
    public async Task AFailureTakesBackWhatWasAlreadyMoved()
    {
        _host.Survivors = [new(Path.Combine(_data.Programs, "beta", "app.exe"), true)];
        await Session().Change(Target);
        AssertStillAtHome();
        Assert.Equal((RelocationStep.Failed, "有程序无法关闭：app.exe。它以管理员身份运行，请手动退出后重试。应用仍在原位置。"), (_toast[^1].Step, _toast[^1].Text));
    }

    [Fact]
    public async Task ConflictsAndSpaceAreCheckedBeforeAsking()
    {
        Directory.CreateDirectory(Path.Combine(Target, "beta"));
        await Session().Change(Target);
        Assert.Contains("新位置已有同名文件夹：beta。", Assert.Single(_notices));
        Directory.Delete(Path.Combine(Target, "beta"));
        (_sameVolume, _free) = (false, 3);
        await Session().Change(Target);
        Assert.Matches("需要 .+，可用 3 B。", _notices[^1]);
        AssertStillAtHome();
        Assert.Empty(_questions);
    }

    [Fact]
    public async Task NothingChangesWhileAnApplicationIsBusy()
    {
        await _session.Reload();
        using var answered = new ManualResetEventSlim();
        (_host.NeedsAdministrator, _host.DuringUac) = (true, answered.Wait); // 停在 UAC 上，不然应用一眨眼就打开了
        var opening = _session.Open(_session.Apps[0]);
        try
        {
            await Session().Change(Target);
            Assert.StartsWith("Warning 暂时不能更改", Assert.Single(_notices));
        }
        finally { answered.Set(); }
        await opening;
    }

    [Fact]
    public async Task AnUnavailableLocationIsLeftBehindOnlyAfterAsking()
    {
        _settings.AppStore.InstallLocation.Value = _temporary.File("unplugged");
        _answer = _ => false;
        await Session().Change(Target);
        Assert.Contains("其中的应用不会被迁移", Assert.Single(_questions));
        Assert.Equal(_temporary.File("unplugged"), _location.Folder);
        _answer = _ => true;
        await Session().Change(Target);
        Assert.Equal(Target, _location.Folder);
    }

    // ---- 权限 ----

    /// <summary>一个写不进去的位置：同名的文件占着。</summary>
    private string Unwritable()
    {
        File.WriteAllText(Target, "");
        return Target;
    }

    [Fact]
    public async Task PermissionIsAskedForAndThenTheChangeGoesOn()
    {
        var target = Unwritable();
        _grant = folder =>
        {
            File.Delete(folder);
            return true;
        };
        await Session().Change(target);
        Assert.StartsWith("没有写入权限：", _questions[0]);
        AssertMoved();
    }

    [Theory]
    [InlineData(null, 0)] // UAC 里点了「否」：等于取消，不说话
    [InlineData(true, 1)] // 说是给了，还是写不进去
    [InlineData(false, 1)]
    public async Task WithoutPermissionNothingChanges(bool? granted, int notices)
    {
        var target = Unwritable();
        _grant = _ => granted;
        await Session().Change(target);
        Assert.Equal(notices, _notices.Count(n => n.StartsWith("Error 仍无法写入该文件夹", StringComparison.Ordinal)));
        Assert.True(_location.IsStandard);
        Assert.Equal(LocationState.Idle, _location.State);
    }

    [Fact]
    public void PlacesThatWouldLoseApplicationsAreRefused()
    {
        var current = _data.Programs;
        string? Problem(string target) => Relocation.Problem(target, current, _data.App, _data.Root);
        Assert.Contains("网络", Problem(@"\\server\share"));
        Assert.Contains("根目录", Problem(Path.GetPathRoot(_temporary.File("x"))!));
        Assert.Contains("程序目录", Problem(Path.Combine(_data.App, "Apps")));
        Assert.Contains("数据目录", Problem(Path.Combine(_data.Root, "AppStoreCache")));
        Assert.Null(Problem(Target));
        current = Path.Combine(Target, "Apps");
        Assert.Contains("里面、外面", Problem(Target));
        Assert.Contains("里面、外面", Problem(Path.Combine(current, "inner")));
        Assert.Null(Problem(current + "2"));
        // 换一种写法指向数据目录也认得出。
        Directory.CreateDirectory(_data.Root);
        Directory.CreateSymbolicLink(_temporary.File("alias"), _data.Root);
        Assert.Contains("数据目录", Problem(Path.Combine(_temporary.File("alias"), "Apps")));
    }

    // ---- 搬到一半 ----

    private RelocationJournal Journal(params string[] folders) => new(_data.Programs, Target, new(folders), "t0ken");

    [Fact]
    public void AFailedCopyLeavesNothingBehind()
    {
        Directory.CreateSymbolicLink(Path.Combine(_data.Programs, "beta", "link"), _temporary.File("anything"));
        Directory.CreateDirectory(Target);
        var e = Assert.Throws<RelocationException>(() => Relocation.Move(Journal("alpha", "beta"), 100, _host, _ => { }, default));
        Assert.Contains("有链接，无法迁移", e.Message);
        Assert.True(e.IsClean);
        AssertStillAtHome();
    }

    [Fact]
    public void AFailedRenamePutsTheFirstOnesBack()
    {
        Directory.CreateDirectory(Path.Combine(Target, "beta"));
        Assert.True(Assert.Throws<RelocationException>(() => Relocation.Move(Journal("alpha", "beta"), 0, _host, _ => { }, default)).IsClean);
        Assert.Equal(["alpha", "beta"], Under(_data.Programs));
        Assert.Equal(["beta"], Under(Target));
    }

    [Fact]
    public void QuittingInTheMiddleOfACopyStopsIt()
    {
        Directory.CreateDirectory(Target);
        var stop = new CancellationTokenSource();
        Assert.Equal("迁移被中断。", Assert.Throws<RelocationException>(() => Relocation.Move(Journal("alpha", "beta"), 100, _host, _ => stop.Cancel(), stop.Token)).Message);
        AssertStillAtHome();
    }

    [Fact]
    public async Task AfterAPowerCutAnUncommittedMoveIsUndone()
    {
        // 同一个盘：alpha 已经改名过去；跨盘：beta 复制了一半，还在临时文件夹里。
        Directory.CreateDirectory(Path.Combine(Target, ".beta.relocating-t0ken"));
        Directory.Move(Path.Combine(_data.Programs, "alpha"), Path.Combine(Target, "alpha"));
        _settings.AppStore.Relocation.Value = Journal("alpha", "beta").Write();
        await Session().Recover();
        AssertStillAtHome();
    }

    [Fact]
    public async Task AfterAPowerCutACommittedMoveIsFinished()
    {
        Directory.CreateDirectory(Path.Combine(Target, "alpha"));
        _settings.AppStore.Relocation.Value = Journal("alpha", "beta").Write();
        _settings.AppStore.InstallLocation.Value = Target;
        await Session().Recover();
        Assert.Equal(["beta"], Under(_data.Programs)); // 新位置里没有的那份不删
        Assert.Equal(RelocationJournal.None, _settings.AppStore.Relocation.Value);
    }

    [Fact]
    public async Task RecoveryWaitsWhileTheOldLocationIsUnplugged()
    {
        var journal = (Journal("alpha") with { Source = _temporary.File("unplugged") }).Write();
        _settings.AppStore.Relocation.Value = journal;
        await Session().Recover();
        Assert.Equal(journal, _settings.AppStore.Relocation.Value);
    }

    [Theory]
    [InlineData("""{"source": "a"}""")]
    [InlineData("""{"source": "a", "target": "b", "token": "t", "folders": ["../x"]}""")]
    [InlineData("""{"source": "a", "target": "b", "token": "t", "folders": [".."]}""")]
    [InlineData("""{"source": "a", "target": "b", "token": "t", "folders": [3]}""")]
    [InlineData("[]")]
    public async Task ARecordThatMakesNoSenseIsThrownAway(string json)
    {
        _settings.AppStore.Relocation.Value = new(json);
        await Session().Recover();
        AssertStillAtHome();
    }

    // ---- 切换存储模式之前的检查 ----

    private StorageSwitch Switch() => new(_data, Path.Combine(_temporary.File("app"), "DJCatPro"), _session, _location, _host, this) { FreeSpace = _ => _free };

    [Fact]
    public async Task SwitchingStorageSaysHowMuchAndWhatGetsClosed()
    {
        Directory.CreateDirectory(_data.App);
        _host.Running.Add(Path.Combine(_data.Programs, "beta"));
        var storage = Switch();
        Assert.True(await storage.Prepare());
        Assert.True(storage.Size > 0);
        var question = Assert.Single(_questions);
        Assert.StartsWith("切换到便携版：全部数据（", question);
        Assert.EndsWith("未保存的内容会丢失：\n· Demo", question);
        Assert.Equal(["close data"], _host.Calls);
    }

    [Fact]
    public async Task SwitchingStorageStopsWhenItCannotWork()
    {
        File.WriteAllText(_data.App, ""); // 一个文件里面写不进东西
        Assert.False(await Switch().Prepare());
        Assert.Contains("没有写入", Assert.Single(_notices));
        File.Delete(_data.App);
        Directory.CreateDirectory(_data.App);
        _free = 1;
        Assert.False(await Switch().Prepare());
        Assert.Contains("磁盘空间不足", _notices[^1]);
        Assert.Empty(_questions);
        _free = long.MaxValue;
        _answer = _ => false;
        Assert.False(await Switch().Prepare());
        Assert.Empty(_host.Calls);
        _answer = _ => true;
        _host.Survivors = [new("C:/a/app.exe", true)];
        Assert.False(await Switch().Prepare());
        Assert.Contains("有程序无法关闭：app.exe。它以管理员身份运行，请手动退出后重试。", _notices[^1]);
        _location.State = LocationState.Checking;
        Assert.False(await Switch().Prepare());
        Assert.StartsWith("Warning 暂时不能切换", _notices[^1]);
    }
}
