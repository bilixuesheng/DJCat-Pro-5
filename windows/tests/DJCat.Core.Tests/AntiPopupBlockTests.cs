using System.Text.Json.Nodes;
using DJCat.Core.Compatibility;
using DJCat.Core.Settings;
using DJCat.Core.Time;

namespace DJCat.Core.Tests;

public sealed class AntiPopupBlockTests : IDisposable
{
    private static readonly JsonObject Pro5 = Golden.Load("disguise");
    private static readonly string Honest = (string)Pro5["honest"]!;
    private readonly TemporaryFolder _temporary = new();
    private readonly FakeHost _host = new();
    private SettingsFile _file = null!;
    private CompatibilitySettings _settings = null!;

    private string App => _temporary.File("DJCat Pro");
    private string Program => Path.Combine(App, "djcat.exe");

    public AntiPopupBlockTests()
    {
        Directory.CreateDirectory(App);
        File.WriteAllText(Path.Combine(App, "updater.exe"), "");
    }

    public void Dispose()
    {
        _file?.Dispose();
        _temporary.Dispose();
    }

    /// <summary>像每次启动那样从设置文件建一份；那天是 2026-11-27。</summary>
    private AntiPopupBlock Open(string? onDisk = null)
    {
        _file?.Dispose();
        _file = new SettingsFile(_temporary.File("UserConfig.json"));
        var settings = new AppSettings(_file, isWindows11: true);
        _settings = settings.Compatibility;
        var clock = new Clock(settings.Time, new FakeTime(new(2026, 11, 27, 0, 30, 0, TimeSpan.FromHours(8))));
        return new AntiPopupBlock(_settings, _file, clock, _host, Program, Honest, () => onDisk);
    }

    private AntiPopupBlock Open(JsonNode row, string? onDisk = null)
    {
        File.WriteAllText(_temporary.File("UserConfig.json"), new JsonObject
        {
            ["Compatibility"] = new JsonObject
            {
                ["AntiPopupBlock"] = row["enabled"]!.DeepClone(), ["AntiPopupBlockMode"] = (string?)row["mode"] ?? "auto", ["AntiPopupBlockRotateDays"] = (int?)row["days"] ?? 3,
                ["AntiPopupBlockRotatedOn"] = (string?)row["rotatedOn"] ?? "2026-11-27", ["DisguisedProductName"] = (string?)row["name"] ?? "SmartClass 4",
            },
        }.ToJsonString());
        return Open(onDisk);
    }

    [Fact]
    public void RotatesOnTheSameDaysAsPro5()
    {
        foreach (var row in Pro5["plans"]!.AsArray())
        {
            var block = Open(row!);
            _host.Calls.Clear();

            var restarts = block.Rotate(silent: false);

            Assert.True((bool)row!["rotates"]! == restarts, row.ToJsonString());
            Assert.Equal(restarts ? 1 : 0, _host.Calls.Count);
            Assert.Equal(restarts, _settings.DisguisedProductName.Value != "SmartClass 4");
            Assert.Equal((string?)row["baseline"] ?? (string)row["rotatedOn"]!, _settings.AntiPopupBlockRotatedOn.Value);
        }
    }

    [Theory]
    [InlineData(true, "1")] // 开机静默启动的，重启回来主窗口不能弹在投影上
    [InlineData(false, "0")]
    public void RotatingHandsTheNewNameToTheUpdaterAfterSavingIt(bool silent, string flag)
    {
        var block = Open(new JsonObject { ["enabled"] = true, ["rotatedOn"] = "2026-11-24" });

        Assert.True(block.Rotate(silent));

        var saved = JsonNode.Parse(File.ReadAllText(_file.Path))!["Compatibility"]!;
        Assert.Equal("2026-11-27", (string?)saved["AntiPopupBlockRotatedOn"]);
        Assert.Equal($"start updater.exe --stamp-product-name {Environment.ProcessId} {Program} {saved["DisguisedProductName"]} {flag}", _host.Calls.Single());
    }

    [Fact]
    public void RandomNamesAreMadeLikePro5()
    {
        var words = Pro5["words"]!.AsArray().Select(list => string.Join('|', list!.AsArray())).ToArray();
        var block = Open();
        var names = Enumerable.Range(0, 500).Select(_ => block.Suggest()).ToList();

        Assert.All(names, name => Assert.Matches($"^({words[0]})({words[1]})({words[2]})? [2-9]$", name));
        Assert.True(names.Distinct().Count() > 400);
    }

    [Fact]
    public void TheNameIsLostWhenTheFileDoesNotCarryIt()
    {
        foreach (var row in Pro5["names"]!.AsArray())
            Assert.True((bool)row!["isLost"]! == Open(row, (string?)row["current"]).IsNameLost, row.ToJsonString());

        var block = Open(new JsonObject { ["enabled"] = true }, Honest);
        Assert.True(block.IsNameLost);
        block.DismissLostName();
        Assert.False(block.IsNameLost);
    }

    [Fact]
    public void TurningOnPicksANewNameOnlyUnderAutomaticManagement()
    {
        var automatic = Open(new JsonObject { ["enabled"] = false, ["rotatedOn"] = "" });
        var handed = 0;
        automatic.Handed += () => handed++;
        Assert.Null(automatic.Turn(true));
        Assert.Equal((1, true, "2026-11-27"), (handed, _settings.AntiPopupBlock.Value, _settings.AntiPopupBlockRotatedOn.Value));
        Assert.NotEqual("SmartClass 4", _settings.DisguisedProductName.Value);
        Assert.EndsWith($" {_settings.DisguisedProductName.Value} 0", _host.Calls.Single());

        Assert.Null(Open(new JsonObject { ["enabled"] = false, ["mode"] = "manual" }).Turn(true));
        Assert.EndsWith(" SmartClass 4 0", _host.Calls[1]);
    }

    [Fact]
    public void TurningOffBringsTheHonestNameBackAndKeepsTheOther()
    {
        Assert.Null(Open(new JsonObject { ["enabled"] = true, ["rotatedOn"] = "2026-11-25" }).Turn(false));

        Assert.EndsWith($" {Honest} 0", _host.Calls.Single());
        Assert.Equal((false, "SmartClass 4", "2026-11-25"), (_settings.AntiPopupBlock.Value, _settings.DisguisedProductName.Value, _settings.AntiPopupBlockRotatedOn.Value));
    }

    [Fact]
    public void RenamingStartsTheCountAgain()
    {
        Assert.Null(Open(new JsonObject { ["enabled"] = true, ["mode"] = "manual", ["rotatedOn"] = "2026-11-25" }).Rename("课堂助手"));

        Assert.EndsWith(" 课堂助手 0", _host.Calls.Single());
        Assert.Equal(("课堂助手", "2026-11-27"), (_settings.DisguisedProductName.Value, _settings.AntiPopupBlockRotatedOn.Value));
    }

    [Fact]
    public void ALostNameIsPutBackAsItWas()
    {
        Assert.Null(Open(new JsonObject { ["enabled"] = true, ["rotatedOn"] = "2026-11-25" }, Honest).Restore());

        Assert.EndsWith(" SmartClass 4 0", _host.Calls.Single());
        Assert.Equal("2026-11-25", _settings.AntiPopupBlockRotatedOn.Value);
    }

    [Fact]
    public void AReplacedProgramGetsItsNameBackByItself()
    {
        Assert.True(Open(new JsonObject { ["enabled"] = true, ["rotatedOn"] = "2026-11-25" }, Honest).Recover(silent: true));
        Assert.EndsWith(" SmartClass 4 1", _host.Calls.Single());
        Assert.Equal("2026-11-25", _settings.AntiPopupBlockRotatedOn.Value);

        Assert.False(Open("SmartClass 4").Recover(silent: true)); // 改好了
        Assert.True(Open(Honest).Recover(silent: false)); // 又重装了一次
        Assert.Equal(2, _host.Calls.Count);
    }

    [Fact]
    public void ARenamingThatDidNotWorkIsNotRepeatedAtEveryStart()
    {
        Assert.Null(Open(new JsonObject { ["enabled"] = false }, Honest).Turn(true));
        for (var start = 0; start < 2; start++)
        {
            var block = Open(Honest); // UAC 点了「否」，还是原来的名字
            Assert.False(block.Recover(silent: false));
            Assert.True(block.IsNameLost); // 请人点「立即恢复」
        }
        Assert.Single(_host.Calls);

        Assert.Null(Open(Honest).Restore());
        Assert.False(Open(_settings.DisguisedProductName.Value).Recover(silent: false));
        Assert.True(Open(Honest).Recover(silent: false));
    }

    [Fact]
    public void RecoveringNeedsTheSwitchAndTheUpdater()
    {
        Assert.False(Open(new JsonObject { ["enabled"] = false }, "SmartClass 4").Recover(silent: false));
        File.Delete(Path.Combine(App, "updater.exe"));
        Assert.False(Open(new JsonObject { ["enabled"] = true }, Honest).Recover(silent: false));
        Assert.Empty(_host.Calls);
        File.WriteAllText(Path.Combine(App, "updater.exe"), "");
        Assert.True(Open(Honest).Recover(silent: false)); // 没交出去的不算试过
    }

    public static TheoryData<string, string> Obstacles => new()
    {
        { "没有更新器", "找不到 updater.exe，无法改名生效。" },
        { "更新器打不开", "无法启动助手改名，请稍后再试。" },
        { "设置存不下来", "设置没能存盘" }, // 存不下来还重启的话，下次启动又到点，一直转圈
    };

    [Theory]
    [MemberData(nameof(Obstacles))]
    public void WhenItCannotBeDoneNothingChangesAndTheReasonIsGiven(string obstacle, string reason)
    {
        var block = Open(new JsonObject { ["enabled"] = true, ["rotatedOn"] = "2026-11-24" });
        var handed = 0;
        block.Handed += () => handed++;
        if (obstacle == "没有更新器") File.Delete(Path.Combine(App, "updater.exe"));
        if (obstacle == "更新器打不开") _host.StartFails = new System.ComponentModel.Win32Exception(5);
        if (obstacle == "设置存不下来") Directory.CreateDirectory(_file.Path + ".tmp");

        Assert.StartsWith(reason, block.Turn(false));
        Assert.StartsWith(reason, block.Rename("课堂助手"));
        Assert.Equal((true, "SmartClass 4", "2026-11-24"), (_settings.AntiPopupBlock.Value, _settings.DisguisedProductName.Value, _settings.AntiPopupBlockRotatedOn.Value));

        Assert.False(block.Rotate(silent: true));
        Assert.StartsWith(reason, block.Problem);
        Assert.Equal(("SmartClass 4", 0), (_settings.DisguisedProductName.Value, handed));
        if (obstacle == "设置存不下来") Directory.Delete(_file.Path + ".tmp");
        Assert.False(Open("SmartClass 4").Rotate(silent: true)); // 下次启动不再试，等下一个周期
    }

    [Fact]
    public void OnlyUsableNamesAreAccepted()
    {
        foreach (var row in Pro5["customs"]!.AsArray()) Assert.Equal((string?)row!["name"], Open().Accept((string)row["text"]!));
    }

    [Fact]
    public void TheTipShowsLikePro5()
    {
        foreach (var row in Pro5["tips"]!.AsArray())
        {
            var block = Open(row!);
            if ((bool)row!["now"]!) block.HideTip();
            if ((bool)row["forever"]!) block.DismissTip();

            Assert.True((bool)row["shown"]! == block.ShowsTip, row.ToJsonString());
        }

        Open(new JsonObject { ["enabled"] = false }).HideTip();
        Assert.True(Open().ShowsTip); // 只藏到下次启动
        Open().DismissTip();
        Assert.False(Open().ShowsTip);
    }
}
