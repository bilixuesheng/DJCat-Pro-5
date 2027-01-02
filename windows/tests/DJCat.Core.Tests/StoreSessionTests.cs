using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using DJCat.Core.AppStore;
using DJCat.Core.Diagnostics;
using DJCat.Core.Home;
using DJCat.Core.Settings;
using DJCat.Core.Storage;

namespace DJCat.Core.Tests;

public sealed class StoreSessionTests : IDisposable, IMessages
{
    private const string Icon = "https://example.test/icon.png";

    private readonly TemporaryFolder _temporary = new();
    private readonly SettingsFile _file;
    private readonly AppSettings _settings;
    private readonly DataFolder _data;
    private readonly FakeHost _host = new();
    private readonly InstallLocation _location;
    private readonly ImageCache _images;
    private readonly HttpClient _http;
    private readonly StoreSession _session;
    private readonly List<string> _notices = [];
    private readonly List<string> _questions = [];
    private JsonArray _catalog = [Packages.Json()];
    private HttpStatusCode _status = HttpStatusCode.OK;
    private Func<bool> _answer = () => true;
    private TaskCompletionSource? _hold; // 安装包先压着不给
    private int _downloads, _imageRequests;
    private bool _goodImages = true;

    public StoreSessionTests()
    {
        _file = new(_temporary.File("UserConfig.json"));
        _settings = new(_file, true);
        _data = new(_temporary.File("app"), _temporary.File("data"), false);
        _location = new(_settings.AppStore, _data.Programs);
        _http = new(new Server(this));
        _images = new(_data.AppStoreCache, _http, (_, _) => Task.FromResult(_goodImages));
        _session = Session();
    }

    private StoreSession Session() => new(new ApplicationStore(_location, _host, "x86_64"), _location, new(_http, "https://api.test/"), _images, _settings.HomePage.PinnedApplicationCards, _data.AppStoreDownloads, this);

    public void Dispose()
    {
        _session.Dispose();
        _file.Dispose();
        _temporary.Dispose();
    }

    void IMessages.Show(NoticeLevel level, string title, string text, int seconds) => _notices.Add($"{level} {title}");

    Task<bool> IMessages.Ask(string title, string text, string yes)
    {
        _questions.Add($"{title}：{text}");
        return Task.FromResult(_answer());
    }

    private sealed class Server(StoreSessionTests test) : HttpMessageHandler
    {
        private readonly byte[] _package = File.ReadAllBytes(test._temporary.Zip());

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var response = request.RequestUri!.AbsolutePath switch
            {
                "/app-store/catalog" => new(test._status) { Content = new StringContent(new JsonObject { ["apps"] = test._catalog.DeepClone() }.ToJsonString(), Encoding.UTF8) },
                "/icon.png" => Image(),
                var path when path.EndsWith("/download") => await Package(),
                _ => new(HttpStatusCode.NotFound),
            };
            response.RequestMessage = request;
            return response;

            HttpResponseMessage Image()
            {
                Interlocked.Increment(ref test._imageRequests);
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) };
            }

            async Task<HttpResponseMessage> Package()
            {
                Interlocked.Increment(ref test._downloads);
                if (test._hold is { } hold) await hold.Task.WaitAsync(cancel);
                return FakeServer.Serve(request, _package);
            }
        }
    }

    private StoreApp App => _session.Apps.Single(a => a.Id == 7);

    private async Task<StoreApp> Installed()
    {
        await _session.Load();
        await _session.Act(App, true);
        _notices.Clear();
        return App;
    }

    [Fact]
    public async Task DownloadingInstallsAndTheButtonFollows()
    {
        SynchronizationContext.SetSynchronizationContext(new OneAtATime());
        List<AppWork> works = [];
        List<int> unpacked = [];
        await _session.Load();
        Assert.Equal(new("下载", true), _session.ButtonFor(App, true));
        _session.WorkChanged += _ =>
        {
            var button = _session.ButtonFor(App, true);
            works.Add(button.Work);
            if (button.Work == AppWork.Installing) unpacked.Add(button.Percent);
        };
        await _session.Act(App, true);
        Assert.Equal([AppWork.Downloading, AppWork.Installing, AppWork.None], works.Distinct());
        Assert.Equal(0, unpacked[0]); // 下载到头的 100 不带进安装里
        Assert.Equal(new("打开", true), _session.ButtonFor(App, true));
        Assert.Equal(["Success 安装完成"], _notices);
        Assert.Empty(Directory.GetFiles(_data.AppStoreDownloads));
        await _session.Act(App, true);
        Assert.Equal(["start app.exe"], _host.Calls);
    }

    [Fact]
    public async Task TappingADownloadAgainCancelsItQuietly()
    {
        await _session.Load();
        _hold = new();
        var work = _session.Act(App, true);
        Assert.True(_session.IsTransferring);
        await _session.Act(App, true);
        await work.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(new("下载", true), _session.ButtonFor(App, true));
        Assert.Empty(_notices);
        Assert.False(_session.IsWorking);
    }

    [Fact]
    public async Task AtMostThreeDownloadAtOnce()
    {
        _catalog = [.. Enumerable.Range(1, 4).Select(i => Packages.Json(id: i, folder: $"demo{i}"))];
        await _session.Load();
        _hold = new();
        var works = _session.Apps.Take(3).Select(a => _session.Act(a, true)).ToArray();
        await _session.Act(_session.Apps[3], true);
        Assert.Equal(["Warning 下载任务已满"], _notices);
        _hold.SetResult();
        await Task.WhenAll(works);
        Assert.Equal(3, _session.Apps.Count(a => a.Installed is not null));
    }

    [Fact]
    public async Task AnUpdateIsOfferedAndARunningApplicationIsAskedAboutFirst()
    {
        var app = await Installed();
        _catalog = [Packages.Json("3.0.0")];
        await _session.Load(report: true);
        Assert.Equal(["Success 检查完成"], _notices);
        Assert.Equal("更新", _session.ButtonFor(App, true).Text);
        Assert.Equal("打开", _session.ButtonFor(App, false).Text); // “全部应用”里的卡片只管打开

        _host.Running.Add(app.Installed!.Folder);
        _answer = () => false;
        await _session.Act(App, true);
        Assert.Contains("正在运行", _questions.Single());
        Assert.Equal("2.0.0", App.Installed!.Version);
        _answer = () => true;
        await _session.Act(App, true);
        Assert.Equal("3.0.0", App.Installed!.Version);
        Assert.Contains("close demo", _host.Calls);
    }

    [Fact]
    public async Task UpdatesAreFoundAtStartWithoutOpeningTheStore()
    {
        var time = new FakeTime(new(2026, 12, 24, 2, 32, 0, TimeSpan.Zero));
        _status = HttpStatusCode.BadGateway;
        await _session.Start(time); // 什么都没装，用不着问
        Assert.Equal(0, time.Waiting);
        _status = HttpStatusCode.OK;
        await Installed();
        Assert.False(_session.HasUpdates);

        // 重新打开程序，网络还没通。
        (_catalog, _status) = ([Packages.Json("3.0.0")], HttpStatusCode.BadGateway);
        var images = _imageRequests;
        using var session = Session();
        var start = session.Start(time);
        while (time.Waiting == 0) await Task.Delay(10);
        Assert.False(session.HasUpdates);
        _status = HttpStatusCode.OK;
        time.Pass(TimeSpan.FromSeconds(30));
        await start;
        Assert.True(session.HasUpdates);
        Assert.False(session.IsLoaded); // 打开页面时照常加载
        Assert.Equal((0, images), (_notices.Count, _imageRequests)); // 不打扰人，也不下图片

        await session.Act(session.Apps.Single(), true);
        Assert.False(session.HasUpdates);
    }

    [Fact]
    public async Task UninstallingAsksAndSaysWhenItIsRunning()
    {
        var app = await Installed();
        await _session.Uninstall(app);
        Assert.DoesNotContain("正在运行", _questions.Single());
        Assert.Null(App.Installed);
        Assert.Equal(["Success 已卸载"], _notices);
    }

    [Fact]
    public async Task ACatalogThatCannotBeLoadedKeepsWhatIsKnown()
    {
        await Installed();
        _status = HttpStatusCode.BadGateway;
        await _session.Load();
        Assert.Equal("服务器返回 HTTP 502", _session.Error);
        Assert.Equal(["Error 应用目录加载失败"], _notices);
        Assert.Equal(7, _session.Apps.Single().Id);
        Assert.False(_session.IsLoading);
    }

    [Fact]
    public async Task ADownloadThatFailsSaysWhy()
    {
        _catalog = [Packages.Json(folder: "../bad")];
        await _session.Load();
        await _session.Act(App, true);
        Assert.Equal(["Error 安装失败"], _notices);
        Assert.False(_session.IsWorking);
    }

    [Fact]
    public async Task PinnedCardsAppearOnTheHomePageAndOpen()
    {
        SynchronizationContext.SetSynchronizationContext(new OneAtATime()); // 图片下好时改的是同一份设置，程序里它们都在界面线程上
        _settings.HomePage.VisibleDefaultCards.Value = new([]);
        var board = new HomeBoard(_settings.HomePage);
        var app = await Installed();
        _session.TogglePin(app);
        _session.TogglePin(app, app.Presets[0]);
        Assert.Equal(["app:7:0", "app:7:3"], board.Cards.Select(c => c.Key));
        Assert.All(board.Cards, c => Assert.Equal(HomeCardSource.Application, c.Source));
        Assert.EndsWith(".png", board.Cards[0].Icon.File); // 目录加载时图片已经下好了
        Assert.True(await _session.OpenPinned(board.Pinned("app:7:3")!));
        Assert.Equal("start app.exe --lesson", _host.Calls[^1]);

        // 目录里改了名，卡片跟着改。
        _catalog[0]!["name"] = "新名字";
        await _session.Load();
        Assert.Equal("新名字", board.Cards[0].Title);

        board.Remove("app:7:3");
        Assert.False(_session.IsPinned(7, 3));
        _session.TogglePin(App);
        Assert.Empty(board.Cards);
    }

    [Fact]
    public async Task APinnedCardWhoseApplicationIsGoneSaysSo()
    {
        var app = await Installed();
        _session.TogglePin(app);
        await _session.Uninstall(app);
        _notices.Clear();
        Assert.False(await _session.OpenPinned(_session.Pins.Single()));
        _settings.AppStore.InstallLocation.Value = _temporary.File("unplugged");
        Assert.False(await _session.OpenPinned(_session.Pins.Single()));
        Assert.Equal(["Warning 应用尚未安装", "Warning 应用安装位置不可用"], _notices);
    }

    // ---- 图片和缓存 ----

    [Fact]
    public async Task ImagesAreNamedLikePro5()
    {
        foreach (var (address, name) in Golden.Load("store")["images"]!.AsObject()) Assert.Equal((address, (string)name!), (address, Path.GetFileName(_images.PathOf(address))));
        Assert.Equal("", _images.PathOf("http://example.test/a.png"));
        await Assert.ThrowsAsync<StoreException>(() => _images.Get("http://example.test/a.png", default));
    }

    [Fact]
    public async Task AnImageIsDownloadedOnceAndAgainWhenItIsBroken()
    {
        var path = await _images.Get(Icon, default);
        Assert.Equal(path, await _images.Get(Icon, default));
        Assert.Equal((1, path), (_imageRequests, _images.Cached(Icon)));
        _goodImages = false;
        Assert.Contains("不是有效图片", (await Assert.ThrowsAsync<StoreException>(() => _images.Get(Icon, default))).Message);
        Assert.Equal(2, _imageRequests);
        Assert.DoesNotContain(Directory.GetFiles(_data.AppStoreCache), f => f.EndsWith(".part"));
    }

    [Fact]
    public async Task ImagesNotUsedForAWeekAreSwept()
    {
        string used = await _images.Get(Icon, default), old = Path.Combine(_data.AppStoreCache, "old.png");
        File.WriteAllText(old, "x");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-8));
        _images.Sweep(DateTime.UtcNow);
        Assert.True(File.Exists(used) && !File.Exists(old));
        File.WriteAllText(old, "x");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-8));
        _images.Sweep(DateTime.UtcNow); // 离上次不满七天
        Assert.True(File.Exists(old));
    }

    [Fact]
    public async Task ClearingTheCacheKeepsTheImagesOfPinnedCards()
    {
        var app = await Installed();
        _session.TogglePin(app);
        var cache = new AppCache(_session, _images, new LogFiles(_data));
        Directory.CreateDirectory(_data.App);
        File.WriteAllText(Path.Combine(_data.App, "updater.log"), "1234");
        File.WriteAllText(Path.Combine(_data.AppStoreCache, "other.png"), "12345");
        Assert.Equal(12, cache.Size);

        var back = new TaskCompletionSource();
        _session.ImageReady += _ => back.TrySetResult();
        Assert.Null(await cache.Clear());
        await back.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(3, cache.Size);
        Assert.True(File.Exists(_session.Pins.Single().IconPath));
    }

    [Fact]
    public async Task TheCacheIsNotClearedDuringADownload()
    {
        await _session.Load();
        _hold = new();
        var work = _session.Act(App, true);
        var cache = new AppCache(_session, _images, new LogFiles(_data));
        Assert.Contains("正在下载或安装", await cache.Clear());
        Assert.NotEqual("", _images.Cached(Icon));
        _hold.SetResult();
        await work;
        Assert.NotNull(App.Installed);
    }
}
