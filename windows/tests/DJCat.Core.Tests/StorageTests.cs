using System.Text.Json.Nodes;
using DJCat.Core.Storage;

namespace DJCat.Core.Tests;

public sealed class StorageTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private string App => Directory.CreateDirectory(_folder.File("app")).FullName;
    private string Local => Directory.CreateDirectory(_folder.File("local")).FullName;

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void AFolderNextToTheProgramWinsOverTheUsers()
    {
        Directory.CreateDirectory(Path.Combine(Local, "DJCatPro"));
        Assert.Equal(new DataFolder(App, Path.Combine(Local, "DJCatPro"), false), DataFolder.Locate(App, Local));
        Directory.CreateDirectory(Path.Combine(App, "DJCatPro"));
        Assert.Equal(new DataFolder(App, Path.Combine(App, "DJCatPro"), true), DataFolder.Locate(App, Local));
    }

    [Fact]
    public void WithNeitherItIsMadeNextToTheProgramOrElseForTheUser()
    {
        Assert.True(DataFolder.Locate(App, Local) is { IsPortable: true, PortableRefused: false });
        var locked = _folder.File("file"); // 一个文件里面建不了文件夹
        File.WriteAllText(locked, "");
        var folder = DataFolder.Locate(locked, Local);
        Assert.True(folder is { IsPortable: false, PortableRefused: true });
        Assert.True(Directory.Exists(folder.Root));
        Assert.False(DataFolder.Locate(locked, Local).PortableRefused); // 只说一次
    }

    /// <summary>一个放好了设置、日志和一个应用的数据目录；设置里有指向里面和外面的路径。</summary>
    private DataFolder Filled(bool portable)
    {
        var folder = new DataFolder(App, Path.Combine(portable ? App : Local, "DJCatPro"), portable);
        Directory.CreateDirectory(Path.Combine(folder.Programs, "demo"));
        File.WriteAllText(Path.Combine(folder.Programs, "demo", "demo.exe"), "demo");
        Directory.CreateDirectory(folder.Logs);
        File.WriteAllText(Path.Combine(folder.Logs, "a.log"), "日志");
        Save(folder, folder.Root);
        return folder;
    }

    private void Save(DataFolder folder, string root) => File.WriteAllText(folder.Settings, new JsonObject
    {
        ["Banner"] = new JsonObject { ["BannerImagePath"] = Path.Combine(root, "图片", "a.png"), ["Title"] = "标题" },
        ["Outside"] = new JsonObject { ["Path"] = _folder.File("elsewhere.png") },
    }.ToJsonString());

    private void AssertMoved(DataFolder folder, string target)
    {
        Assert.Equal("demo", File.ReadAllText(Path.Combine(target, "Program", "demo", "demo.exe")));
        Assert.Equal("日志", File.ReadAllText(Path.Combine(target, "Log", "a.log")));
        var settings = JsonNode.Parse(File.ReadAllText(Path.Combine(target, "UserConfig.json")))!;
        Assert.Equal(Path.Combine(target, "图片", "a.png"), (string)settings["Banner"]!["BannerImagePath"]!);
        Assert.Equal("标题", (string)settings["Banner"]!["Title"]!);
        Assert.Equal(_folder.File("elsewhere.png"), (string)settings["Outside"]!["Path"]!);
        Assert.Equal(target, DataFolder.Locate(App, Local).Root);
    }

    [Fact]
    public void SwitchingToPortableCopiesAndKeepsTheUsersFolder()
    {
        var folder = Filled(portable: false);
        var target = folder.Other(Local);
        Directory.CreateDirectory(target + ".migrating"); // 上次断电留下的
        File.WriteAllText(Path.Combine(target + ".migrating", "stale"), "");
        StorageMigration.Run(folder, target);
        AssertMoved(folder, target);
        Assert.False(File.Exists(Path.Combine(target, "stale")));
        Assert.False(Directory.Exists(target + ".migrating"));
        Assert.True(File.Exists(folder.Settings));
    }

    [Fact]
    public void SwitchingToInstalledMergesAndRenamesTheOldFolder()
    {
        var folder = Filled(portable: true);
        var target = folder.Other(Local);
        Directory.CreateDirectory(target); // 以前当安装版用过
        File.WriteAllText(Path.Combine(target, "UserConfig.json"), "{}");
        File.WriteAllText(Path.Combine(target, "旧的"), "");
        Directory.CreateDirectory(folder.Root + ".bak");
        StorageMigration.Run(folder, target);
        AssertMoved(folder, target);
        Assert.True(File.Exists(Path.Combine(target, "旧的")));
        Assert.False(Directory.Exists(folder.Root));
        Assert.True(File.Exists(Path.Combine(folder.Root + ".bak-2", "UserConfig.json")));
    }

    [Theory, InlineData(false), InlineData(true)]
    public void AFailedSwitchLeavesTheModeAsItWas(bool portable)
    {
        var folder = Filled(portable);
        File.WriteAllText(folder.Settings, "坏了");
        Assert.ThrowsAny<Exception>(() => StorageMigration.Run(folder, folder.Other(Local)));
        Assert.Equal(folder.Root, DataFolder.Locate(App, Local).Root);
        Assert.Equal("坏了", File.ReadAllText(folder.Settings));
        Assert.False(Directory.Exists(folder.Other(Local) + ".migrating"));
    }

    [Fact]
    public void PathsWrittenThroughALinkAreRebasedToo()
    {
        var folder = Filled(portable: false);
        var link = _folder.File("link");
        Directory.CreateSymbolicLink(link, Local);
        Save(folder, folder.Root); // 存的是真实位置，运行时经链接找到
        var linked = folder with { Root = Path.Combine(link, "DJCatPro") };
        StorageMigration.Run(linked, folder.Other(Local));
        AssertMoved(folder, folder.Other(Local));
    }

    [Fact]
    public void PathsAreRebasedLikePro5()
    {
        var answer = Golden.Load("diagnostics");
        Assert.Equal(answer["rebased"]!.ToJsonString(), StorageMigration.Rebase(answer["settings"], (string)answer["from"]!, (string)answer["to"]!)!.ToJsonString());
    }

    [Fact]
    public void TheCacheCountsAndClearsItsFilesAndTheOldLogs()
    {
        var folder = new DataFolder(App, Local, false);
        var cache = new AppCache(folder);
        Assert.Equal(0, cache.Size);
        Assert.Null(cache.Clear());
        Directory.CreateDirectory(folder.AppStoreDownloads);
        var part = Path.Combine(folder.AppStoreDownloads, "demo.zip.part");
        File.WriteAllText(Path.Combine(folder.AppStoreCache, "a.png"), "123");
        File.WriteAllText(part, new string('x', 4096));
        File.WriteAllText(cache.SweepMarker, "x");
        File.WriteAllText(Path.Combine(App, "updater.log"), "1234");
        Assert.Equal(4103, cache.Size);

        var busy = true;
        cache.IsBusy = () => busy;
        Assert.Contains("正在下载或安装", cache.Clear());
        Assert.Equal(4103, cache.Size);

        busy = false;
        Assert.Null(cache.Clear());
        Assert.Equal(0, cache.Size);
        Assert.True(File.Exists(cache.SweepMarker));
    }

    [Theory, InlineData(0, "0 B"), InlineData(1023, "1023 B"), InlineData(1536, "1.5 KB"), InlineData(5 << 20, "5.0 MB"), InlineData(3L << 40, "3072.0 GB")]
    public void SizesReadLikePro5(long size, string text) => Assert.Equal(text, AppCache.Describe(size));
}
