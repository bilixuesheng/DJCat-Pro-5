using DJCat.Core.Diagnostics;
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
        Assert.True(DataFolder.Locate(App, Local).IsPortable);
        var locked = _folder.File("file"); // 一个文件里面建不了文件夹
        File.WriteAllText(locked, "");
        var folder = DataFolder.Locate(locked, Local);
        Assert.False(folder.IsPortable);
        Assert.True(Directory.Exists(folder.Root));
    }

    [Fact]
    public void LogsOlderThanTwoWeeksGo()
    {
        var logs = Local;
        string old = Log.PathFor(logs, new(2026, 1, 1)), recent = Log.PathFor(logs, new(2026, 1, 10)), other = Path.Combine(logs, "别的.log");
        foreach (var path in (string[])[old, recent, other]) File.WriteAllText(path, "x");
        var now = new DateTime(2026, 1, 20, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(old, now.AddDays(-15));
        File.SetLastWriteTimeUtc(other, now.AddDays(-15));
        File.SetLastWriteTimeUtc(recent, now.AddDays(-13));
        Log.RemoveExpired(logs, now);
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent) && File.Exists(other));
    }
}
