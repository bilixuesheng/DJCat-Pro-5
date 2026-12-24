using System.Text.Json.Nodes;
using DJCat.Core.AppStore;
using DJCat.Core.Network;
using DJCat.Core.Settings;

namespace DJCat.Core.Tests;

public sealed class StoreTests : IDisposable
{
    private static readonly JsonObject Pro5 = Golden.Load("store");
    private readonly TemporaryFolder _folder = new();
    private readonly SettingsFile _file;
    private readonly AppStoreSettings _settings;
    private readonly InstallLocation _location;
    private readonly FakeHost _host = new();
    private readonly ApplicationStore _store;

    public StoreTests()
    {
        _file = new(_folder.File("UserConfig.json"));
        _settings = new AppSettings(_file, true).AppStore;
        _location = new(_settings, _folder.File("Program"));
        _store = new(_location, _host, "x86_64");
    }

    public void Dispose()
    {
        _file.Dispose();
        _folder.Dispose();
    }

    private InstalledApp Install(string version = "2.0.0", string content = "first", JsonObject? action = null) => _store.Install(Packages.App(version, action: action), _folder.Zip(content: content), default);
    private string Refused(Action work) => Assert.Throws<StoreException>(work).Message;
    private static string Content(InstalledApp app) => File.ReadAllText(Path.Combine(app.Folder, "app.exe"));
    private string[] Leftovers() => [.. Directory.GetDirectories(_location.Folder, ".*").Select(d => Path.GetFileName(d)!)];

    // ---- 与 Pro 5 的答案对照 ----

    [Fact]
    public void VersionsAreOrderedLikePro5()
    {
        var groups = Pro5["versions"]!.AsArray().SelectMany((g, i) => g!.AsArray().Select(v => (Version: (string)v!, Group: i))).ToArray();
        foreach (var a in groups)
        foreach (var b in groups)
            Assert.Equal((a.Version, b.Version, Math.Sign(a.Group - b.Group)), (a.Version, b.Version, Math.Sign(AppVersion.Compare(a.Version, b.Version))));
        Assert.False(AppVersion.IsNewer("1.0", ""));
        Assert.False(AppVersion.IsNewer("", "1.0"));
    }

    [Fact]
    public void NamesAndAddressesAreCheckedLikePro5()
    {
        foreach (var (name, allowed) in Pro5["folders"]!.AsObject()) Assert.Equal((name, (bool)allowed!), (name, SafeNames.IsInstallFolder(name)));
        foreach (var (address, expected) in Pro5["addresses"]!.AsObject()) Assert.Equal((address, (string?)expected), (address, Web.Https(address)));
        Compare("entries", SafeNames.Entry);
        Compare("programs", SafeNames.Program);

        static void Compare(string group, Func<string, string[]> split)
        {
            foreach (var (name, expected) in Pro5[group]!.AsObject())
            {
                string? ours;
                try { ours = string.Join('|', split(name)); }
                catch (StoreException) { ours = null; }
                Assert.Equal((name, expected is null ? null : string.Join('|', expected.AsArray())), (name, ours));
            }
        }
    }

    [Fact]
    public void LinksThatOpenWithoutAnUpdateMatchPro5()
    {
        foreach (var item in Pro5["live"]!.AsArray())
            Assert.Equal((item!["action"]!.ToJsonString(), (bool)item["live"]!), (item["action"]!.ToJsonString(), StorePreset.Live(item["action"]!.AsObject()) is not null));
    }

    [Fact]
    public void PinnedCardsAreReadLikePro5()
    {
        var (raw, cards) = (Pro5["pins"]!["raw"]!, Pro5["pins"]!["cards"]!);
        Assert.Equal(cards.ToJsonString(), PinnedCard.WriteAll(PinnedCard.ReadAll(new(raw.ToJsonString()))).Text);
    }

    [Fact]
    public void ManifestsAndCatalogAreMergedLikePro5()
    {
        var golden = Pro5["apps"]!;
        foreach (var (name, manifest) in golden["installed"]!.AsObject())
        {
            Directory.CreateDirectory(Path.Combine(_location.Folder, name));
            File.WriteAllText(Path.Combine(_location.Folder, name, ApplicationStore.Manifest), manifest is JsonValue text ? (string)text! : manifest!.ToJsonString());
        }
        Assert.Equal((int)golden["synced"]!, _store.SyncManifests(golden["catalog"]!.AsArray()));
        var merged = new JsonArray([.. _store.Merge(golden["catalog"]!.AsArray()).Select(a => new JsonObject
        {
            ["id"] = a.Id, ["listed"] = a.IsListed, ["installed"] = a.Installed?.Version, ["supported"] = a.IsSupported, ["update"] = a.HasUpdate,
            ["action"] = (string?)a.Installed?.OpenAction?["target"], ["presets"] = Titles(a.Presets), ["installed_presets"] = Titles(a.Installed?.Presets ?? []),
        })]);
        Assert.Equal(golden["merged"]!.ToJsonString(), merged.ToJsonString());
        Assert.True(JsonNode.DeepEquals(golden["manifest"], ApplicationStore.Read(Path.Combine(_location.Folder, "five"))!.Manifest));
        Assert.Equal([ApplicationStore.Manifest], Directory.GetFiles(Path.Combine(_location.Folder, "five")).Select(Path.GetFileName));

        static JsonArray Titles(StorePreset[] presets) => new([.. presets.Select(p => (JsonNode)p.Title)]);
    }

    // ---- 安装包 ----

    [Fact]
    public void UnsafePackagesAreRefused()
    {
        Assert.Equal("压缩包包含越界路径", Refused(() => PackageZip.Check(_folder.Zip("../escape.exe"))));
        Assert.Equal("压缩包包含保留文件名", Refused(() => PackageZip.Check(_folder.Zip("root/CON.txt"))));
        Assert.Equal("压缩包不允许包含符号链接", Refused(() => PackageZip.Check(_folder.Zip("root/link.exe", attributes: unchecked((int)0xA1FF0000)))));
        Assert.Equal("压缩包压缩比例异常", Refused(() => PackageZip.Check(_folder.Zip(content: new string('a', 4_000_000)))));
        File.WriteAllText(_folder.File("page.zip"), "<html>不是压缩包</html>");
        Assert.Equal("下载文件不是有效的 ZIP 安装包", Refused(() => PackageZip.Check(_folder.File("page.zip"))));
    }

    [Fact]
    public void ADamagedPackageLeavesTheOldVersion()
    {
        var installed = Install();
        var package = _folder.Zip(content: "damaged-damaged");
        var bytes = File.ReadAllBytes(package);
        // 改掉本地文件头后面的压缩数据，目录还是好的。
        bytes[30 + "root/app.exe".Length + 3] ^= 0x15;
        File.WriteAllBytes(package, bytes);
        PackageZip.Check(package);

        Assert.Equal("下载文件不是有效的 ZIP 安装包", Refused(() => _store.Install(Packages.App("3.0.0"), package, default)));
        Assert.Equal("first", Content(installed));
        Assert.Empty(Leftovers());
    }

    // ---- 安装和更新 ----

    [Fact]
    public void UnpackingReportsHowFarItGot()
    {
        List<int> percents = [];
        PackageZip.Extract(_folder.Zip(content: Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(3_000_000))), _folder.File("unpacked"), percents.Add, default);
        Assert.Equal(percents.Order(), percents);
        Assert.True(percents.Count > 3 && percents[0] < 50 && percents[^1] == 100);
    }

    [Fact]
    public void InstallingDropsTheTopFolderAndUpdatingReplacesEverything()
    {
        var installed = Install();
        Assert.Equal("first", Content(installed));
        File.WriteAllText(Path.Combine(installed.Folder, "obsolete.txt"), "old");
        Install("3.0.0", "updated");
        Assert.Equal("updated", Content(installed));
        Assert.False(File.Exists(Path.Combine(installed.Folder, "obsolete.txt")));
        Assert.Equal("3.0.0", _store.Installed()[7].Version);
        Assert.Empty(Leftovers());
    }

    [Fact]
    public void TheManifestHasEverythingPro5Reads()
    {
        var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(Install().Folder, ApplicationStore.Manifest)))!.AsObject();
        Assert.Equal(["announcement", "description", "developer", "icon_url", "id", "install_dir", "installed_architecture", "manifest_revision", "name", "open_action", "presets", "version"], manifest.Select(p => p.Key).Order());
        Assert.Equal(("Demo", 7, "2.0.0", "demo", "x86_64"), ((string)manifest["name"]!, (int)manifest["id"]!, (string)manifest["version"]!, (string)manifest["install_dir"]!, (string)manifest["installed_architecture"]!));
    }

    [Fact]
    public void AnInstalledApplicationIsNotMovedOrOverwritten()
    {
        Install();
        Assert.Contains("安装目录已变更", Refused(() => _store.Install(Packages.App("3.0.0", folder: "demo-new"), _folder.Zip(), default)));
        Assert.Contains("其他软件占用", Refused(() => _store.Install(Packages.App(id: 8), _folder.Zip(), default)));
        Directory.CreateDirectory(Path.Combine(_location.Folder, "other"));
        Assert.Contains("其他文件占用", Refused(() => _store.Install(Packages.App(id: 9, folder: "other"), _folder.Zip(), default)));
        Assert.Contains("安装目录无效", Refused(() => _store.Install(Packages.App(id: 9, folder: "../other"), _folder.Zip(), default)));
        Assert.Equal("demo", _store.Installed().Single().Value.InstallFolder);
        Assert.Empty(Leftovers());
    }

    [Fact]
    public void ALinkInsideTheOldVersionStopsTheUpdate()
    {
        var installed = Install();
        File.CreateSymbolicLink(Path.Combine(installed.Folder, "link"), _folder.Path);
        Assert.Contains("包含链接", Refused(() => Install("3.0.0")));
        Assert.Equal("first", Content(installed));
    }

    [Fact]
    public void CancelingAnInstallKeepsTheOldVersion()
    {
        var installed = Install();
        Assert.ThrowsAny<OperationCanceledException>(() => _store.Install(Packages.App("3.0.0"), _folder.Zip(), new(true)));
        Assert.Equal("first", Content(installed));
        Assert.Empty(Leftovers());
    }

    [Fact]
    public void AnInterruptedUpdateIsRepairedAtStartup()
    {
        var installed = Install();
        var id = new string('a', 32);
        Directory.Move(installed.Folder, Path.Combine(_location.Folder, $".demo.backup-{id}"));
        Directory.CreateDirectory(Path.Combine(_location.Folder, $".demo.staging-{id}"));
        Directory.CreateDirectory(Path.Combine(_location.Folder, $".other.uninstall-{id}"));
        Directory.CreateDirectory(Path.Combine(_location.Folder, ".keep"));
        _store.Recover();
        Assert.Equal("first", Content(_store.Installed()[7]));
        Assert.Equal([".keep"], Leftovers());
    }

    [Fact]
    public void AMissingCustomLocationIsNotRecreated()
    {
        _settings.InstallLocation.Value = _folder.File("unplugged");
        Assert.False(_location.IsAvailable);
        Assert.Empty(_store.Installed());
        Assert.Contains("不可用", Refused(() => Install()));
        Assert.False(Directory.Exists(_folder.File("unplugged")));
    }

    [Fact]
    public void AfterTheLocationChangesTheApplicationsThereAreUsed()
    {
        Directory.Move(Install().Folder, Path.Combine(Directory.CreateDirectory(_folder.File("Elsewhere")).FullName, "demo"));
        _settings.InstallLocation.Value = _folder.File("Elsewhere");
        Assert.Equal(_folder.File(Path.Combine("Elsewhere", "demo")), _store.Installed()[7].Folder);
        Assert.Equal(_folder.File(Path.Combine("Elsewhere", "demo")), Install("3.0.0").Folder);
    }

    [Fact]
    public void NothingHappensToApplicationsWhileRelocating()
    {
        var installed = Install();
        _location.State = LocationState.Relocating;
        foreach (var work in new Action[] { () => _store.Run(installed), () => _store.Uninstall(7), () => Install() }) Assert.Contains("正在迁移", Refused(work));
        Assert.True(Directory.Exists(installed.Folder));
    }

    // ---- 关闭和卸载 ----

    [Fact]
    public void RunningApplicationsAreClosedBeforeUpdatingAndUninstalling()
    {
        var installed = Install();
        _store.Run(installed);
        _host.Running.Add(installed.Folder);
        Assert.True(_store.IsRunning(installed));
        Install("3.0.0", "new");
        Assert.Equal("new", Content(installed));
        _store.Uninstall(7);
        Assert.Equal(["start app.exe", "close demo", "close demo"], _host.Calls);
        Assert.False(Directory.Exists(installed.Folder));
        Assert.Empty(Leftovers());
        Assert.Empty(_store.Installed());
    }

    [Theory]
    [InlineData(false, "软件无法关闭，请手动退出后重试")]
    [InlineData(true, "软件以管理员身份运行，无法关闭，请手动退出后重试")]
    public void AnApplicationThatCannotBeClosedStaysAndTheReasonIsGiven(bool elevated, string reason)
    {
        var installed = Install();
        _host.Survivors = [new(Path.Combine(installed.Folder, "app.exe"), elevated)];
        Assert.Equal(reason, Refused(() => _store.Uninstall(7)));
        Assert.Equal(reason, Refused(() => Install("3.0.0", "new")));
        Assert.Equal("first", Content(installed));
        Assert.Empty(Leftovers());
    }

    [Fact]
    public void AnEditedManifestCannotSendTheUninstallElsewhere()
    {
        var installed = Install();
        var victim = Directory.CreateDirectory(Path.Combine(_location.Folder, "victim")).FullName;
        installed.Manifest["install_dir"] = "victim";
        File.WriteAllText(Path.Combine(installed.Folder, ApplicationStore.Manifest), installed.Manifest.ToJsonString());
        Assert.Equal("demo", _store.Installed()[7].InstallFolder);
        _store.Uninstall(7);
        Assert.True(Directory.Exists(victim));
        Assert.False(Directory.Exists(installed.Folder));
    }

    [Fact]
    public void UninstallingRemovesEveryCopy()
    {
        var old = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(Install().Folder)!, "demo-old")).FullName;
        File.WriteAllText(Path.Combine(old, ApplicationStore.Manifest), """{"id": 7, "version": "1.0.0"}""");
        Assert.Equal("2.0.0", _store.Installed()[7].Version);
        _store.Uninstall(7);
        Assert.Empty(_store.Installed());
        Assert.False(Directory.Exists(old));
    }

    // ---- 打开 ----

    [Fact]
    public void OpeningARunningProgramAgainOnlyFocusesIt()
    {
        var installed = Install();
        _store.Run(installed);
        _store.Run(installed);
        _store.Run(installed, Packages.Program("app.exe", "--settings"));
        _store.Run(installed, Packages.Program("app.exe", "--settings"));
        Assert.Equal(["start app.exe", "focus", "start app.exe --settings", "focus"], _host.Calls);
    }

    [Fact]
    public void AProgramThatNeedsAdministratorAsksThroughUacOnce()
    {
        var installed = Install(action: Packages.Program("app.exe", "--lesson"));
        _host.NeedsAdministrator = true;
        // 等 UAC 答复的时候别处还能读清单。
        _host.DuringUac = () => Assert.True(Task.Run(_store.Installed).Wait(2000));
        _store.Run(installed);
        _store.Run(installed);
        Assert.Equal(["start app.exe --lesson", "uac app.exe --lesson", "focus"], _host.Calls);
    }

    [Fact]
    public void DecliningUacIsNotAnErrorAndAsksAgainNextTime()
    {
        var installed = Install();
        (_host.NeedsAdministrator, _host.DeclinesUac) = (true, true);
        _store.Run(installed);
        _store.Run(installed);
        Assert.Equal(2, _host.Calls.Count(c => c == "uac app.exe"));
    }

    [Fact]
    public void ActionsAreGuarded()
    {
        var installed = Install();
        foreach (var target in new[] { "bad?.exe", "CON.exe", "folder./app.exe", "../app.exe", "C:\\app.exe" }) Assert.Equal("程序动作路径无效", Refused(() => _store.Run(installed, Packages.Program(target))));
        Assert.Equal("程序文件不存在", Refused(() => _store.Run(installed, Packages.Program("missing.exe"))));
        Assert.Equal("动作参数无效", Refused(() => _store.Run(installed, Packages.Program("app\0.exe"))));
        Assert.Equal("动作参数无效", Refused(() => _store.Run(installed, Packages.Program("app.exe", "a\nb"))));
        Assert.Equal("程序参数无效", Refused(() => _store.Run(installed, new() { ["type"] = "program", ["target"] = "app.exe", ["arguments"] = new JsonObject { ["args"] = "x" } })));
        foreach (var target in new[] { "file:///bad", "C:\\Windows\\System32\\calc.exe", "ms-settings:display", "JavaScript:alert(1)", "没有协议" }) Assert.Equal("系统协议动作被拒绝", Refused(() => _store.Run(installed, new() { ["type"] = "uri", ["target"] = target })));
        Assert.Equal("应用链接必须使用 HTTPS", Refused(() => _store.Run(installed, new() { ["type"] = "url", ["target"] = "https://[" })));
        Assert.Equal("未知的打开动作", Refused(() => _store.Run(installed, new() { ["type"] = "shell", ["target"] = "dir" })));
        Assert.Empty(_host.Calls);
        _store.Run(installed, new() { ["type"] = "uri", ["target"] = "classisland://app" });
        _store.Run(installed, new() { ["type"] = "url", ["target"] = "https://example.test/a" });
        Assert.Equal(["open classisland://app", "open https://example.test/a"], _host.Calls);
    }

    [Fact]
    public void APresetFollowsTheCatalogOnceItIsLoaded()
    {
        var installed = Install();
        var link = new JsonObject { ["type"] = "url", ["target"] = "https://example.test/new" };
        PinnedCard card = new(7, 3, "", "", new(link.ToJsonString()), "", "", "");
        Assert.Equal("app.exe", (string?)installed.ActionFor(card)!["target"]);
        Assert.Equal("https://example.test/new", (string?)installed.ActionFor(card with { Preset = 9 })!["target"]);
        Assert.Null(installed.ActionFor((StorePreset?)null));
        Assert.Equal("https://example.test/new", (string?)installed.ActionFor(new StorePreset(3, "", "", link))!["target"]);
        Assert.Equal("app.exe", (string?)installed.ActionFor(new StorePreset(3, "", "", Packages.Program("new.exe")))!["target"]);
        Assert.Null(installed.ActionFor(new StorePreset(4, "", "", Packages.Program("new.exe"))));
    }

    // ---- 列表 ----

    [Fact]
    public void ListsAreFilteredSortedAndPaged()
    {
        JsonObject App(int id, string name, JsonNode? order = null) => new() { ["id"] = id, ["name"] = name, ["developer"] = "某 Studio", ["recommended"] = id != 2, ["recommended_order"] = order };
        var apps = _store.Merge([App(1, "没排过"), App(2, "不推荐"), App(3, "第二", 1), App(4, "第一", 0)]);
        Assert.Equal([1, 2, 3, 4], StoreListing.Listed(apps, "", false).Select(a => a.Id));
        Assert.Equal([4, 3, 1], StoreListing.Listed(apps, "studio", true).Select(a => a.Id));
        Assert.Equal([2], StoreListing.Listed(apps, "不推荐", false).Select(a => a.Id));
        Assert.Empty(StoreListing.Installed(apps, ""));
        Assert.Equal([1, 1, 2, 3], new[] { 0, 6, 7, 13 }.Select(StoreListing.Pages));
        Assert.Equal([1, 2, 3], new double[] { 639, 640, 900 }.Select(StoreListing.Columns));
    }

    [Fact]
    public void AnAdvertisementButtonOnlyOpensApplicationsAndHttpsPages()
    {
        var ads = Advertisement.ReadAll(JsonNode.Parse("""
            [{"title": "应用", "image_url": "https://a/b.png", "app_id": 3, "button_type": "app"}, {"button_type": "url", "button_url": "https://a"}, {"button_type": "url", "button_url": "http://a"},
             {"button_type": "none", "app_id": 3}, {"app_id": 4}, "坏的"]
            """));
        Assert.Equal([(3, null), (null, "https://a"), (null, null), (null, null), (4, null)], ads.Select(a => (a.App, a.Address)));
    }
}
