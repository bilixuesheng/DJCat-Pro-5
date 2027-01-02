using System.Text.Json;
using System.Text.Json.Nodes;
using DJCat.Core.Settings;
using DJCat.Core.Theming;

namespace DJCat.Core.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private string FilePath => _folder.File("UserConfig.json");

    public void Dispose() => _folder.Dispose();

    private (SettingsFile, AppSettings) Open(string? content = null)
    {
        if (content is not null) File.WriteAllText(FilePath, content);
        var file = new SettingsFile(FilePath);
        return (file, new AppSettings(file, isWindows11: true));
    }

    private static string One(string group, string name, JsonNode? value) => new JsonObject { [group] = new JsonObject { [name] = value } }.ToJsonString();

    private JsonNode Saved() => JsonNode.Parse(File.ReadAllText(FilePath))!;

    [Fact]
    public void EverySettingOfPro5IsHereWithTheSameDefault()
    {
        var (file, _) = Open();
        using (file)
        {
            var ours = file.Settings.ToDictionary(s => (s.Group, s.Name));
            var theirs = Golden.Load("settings")["schema"]!.AsArray();
            foreach (var item in theirs)
            {
                var key = ((string)item!["group"]!, (string)item["name"]!);
                Assert.True(ours.Remove(key, out var setting), $"缺 {key}");
                // null 是“还没迁移”，Pro 6 用 IsStored 表示。
                if (key != ("Personalization", "HasCustomThemeColor")) Assert.True(Same(item["default"], setting!.StoredDefault), $"{key}: {item["default"]} != {setting.StoredDefault}");
            }
            Assert.Equal([("Compatibility", "AntiPopupBlockRenaming")], ours.Keys); // 只有它是 Pro 5 没有的
        }
    }

    [Fact]
    public void ValuesAreReadAndWrittenLikePro5()
    {
        foreach (var item in Golden.Load("settings")["cases"]!.AsArray())
        {
            string group = (string)item!["group"]!, name = (string)item["name"]!;
            var (file, _) = Open(One(group, name, item["stored"]?.DeepClone()));
            using (file)
            {
                var setting = file.Settings.Single(s => s.Group == group && s.Name == name);
                Assert.True(Same(item["expected"], setting.Stored), $"{group}.{name} {item["stored"]?.ToJsonString()}: {item["expected"]?.ToJsonString()} != {setting.Stored?.ToJsonString()}");
            }
        }
    }

    private static bool Same(JsonNode? a, JsonNode? b) => (a, b) switch
    {
        (null, null) => true,
        (null, _) or (_, null) => false,
        // Python 写 0.0 而这里写 0；两边互相都认。
        _ when a.GetValueKind() == JsonValueKind.Number && b.GetValueKind() == JsonValueKind.Number => a.ToJsonString() == b.ToJsonString() || a.GetValue<double>() == JsonNode.Parse(b.ToJsonString())!.GetValue<double>(),
        _ => JsonNode.DeepEquals(JsonNode.Parse(a.ToJsonString()), JsonNode.Parse(b.ToJsonString())),
    };

    [Theory]
    [InlineData("Personalization", "ThemeMode", "\"Purple\"")]
    [InlineData("Personalization", "ThemeMode", "3")]
    [InlineData("Banner", "BannerBrightness", "\"很亮\"")]
    [InlineData("Banner", "ShowBanner", "{}")]
    [InlineData("Broadcast", "BackgroundColor", "\"绿色\"")]
    [InlineData("HomePage", "CardOrder", "\"全屏投送\"")]
    [InlineData("Time", "Offset", "[1]")]
    [InlineData("Software", "Geometry", "null")]
    public void AValueThatMakesNoSenseFallsBackToTheDefault(string group, string name, string stored)
    {
        var (file, _) = Open(One(group, name, JsonNode.Parse(stored)));
        using (file)
        {
            var setting = file.Settings.Single(s => s.Group == group && s.Name == name);
            Assert.True(JsonNode.DeepEquals(setting.StoredDefault, setting.Stored));
        }
    }

    [Fact]
    public void ChangingOneSettingLeavesEverythingElseInTheFile()
    {
        var (file, settings) = Open("""
            {"Experimental": {"ShowFrameRate": true}, "Broadcast": {"Title": "早读 😺", "BackgroundColor": "绿色"}, "以后的": [1, 2.50]}
            """);
        settings.Banner.Brightness.Value = 40;
        settings.Projection.MarkdownEnabled.Value = true;
        file.Dispose();
        var saved = Saved();
        Assert.True((bool)saved["Experimental"]!["ShowFrameRate"]!);
        Assert.Equal("早读 😺", (string?)saved["Broadcast"]!["Title"]);
        Assert.Equal("绿色", (string?)saved["Broadcast"]!["BackgroundColor"]);
        Assert.True((bool)saved["Broadcast"]!["MarkdownEnabled"]!);
        Assert.Equal(40, (int)saved["Banner"]!["BannerBrightness"]!);
        Assert.Equal(2, saved["以后的"]!.AsArray().Count);
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public void ReadingAloneDoesNotTouchTheFile()
    {
        var (file, _) = Open("{ \"Banner\": {\"BannerBrightness\": 400} }");
        file.Dispose();
        Assert.Equal("{ \"Banner\": {\"BannerBrightness\": 400} }", File.ReadAllText(FilePath));
    }

    [Fact]
    public void ChangesReachTheFileOnTheirOwn()
    {
        var (file, settings) = Open();
        using (file)
        {
            for (var i = 0; i < 100; i++) settings.Banner.Brightness.Value = i;
            Assert.True(SpinWait.SpinUntil(() => File.Exists(FilePath) && (int?)Saved()["Banner"]?["BannerBrightness"] == 99, 5000));
        }
    }

    [Fact]
    public void AFileCutShortIsPutAsideNotOverwritten()
    {
        var (file, settings) = Open("{\"Banner\": {\"ShowBan");
        settings.Banner.ShowBanner.Value = false;
        file.Dispose();
        Assert.Equal(FilePath + ".bad", file.CorruptCopy);
        Assert.Equal("{\"Banner\": {\"ShowBan", File.ReadAllText(FilePath + ".bad"));
        Assert.False((bool)Saved()["Banner"]!["ShowBanner"]!);
    }

    [Fact]
    public void AChangeIsAnnouncedOnceAndOnlyWhenTheValueDiffers()
    {
        var (file, settings) = Open();
        using (file)
        {
            var seen = new List<int>();
            settings.Banner.Brightness.Follow(seen.Add);
            settings.Banner.Brightness.Value = 100;
            settings.Banner.Brightness.Value = 250; // 截到 100，和原来一样
            settings.Banner.Brightness.Value = 70;
            Assert.Equal([100, 70], seen);
        }
    }

    [Fact]
    public void AnOldFileGetsItsHomeCardsAndCustomColourFlag()
    {
        var (file, settings) = Open("""
            {"Personalization": {"ThemeColorPreset": "自定义", "CustomThemeColor": "#ff102030"},
             "HomePage": {"CardOrder": ["定时播报", "考试倒计时", "app:1"], "VisibleDefaultCards": ["考试倒计时", "定时任务"]},
             "Tray": {"HomeCardKeys": ["定时任务", "全屏投送"]}}
            """);
        using (file)
        {
            SettingsMigration.Run(settings);
            Assert.True(settings.Personalization.HasCustomThemeColor.Value);
            Assert.Equal(new Argb(16, 32, 48), settings.Personalization.ThemeColor);
            Assert.Equal(["定时播报", "自动任务", "考试倒计时", "全屏时钟", "app:1"], settings.HomePage.CardOrder.Value);
            Assert.Equal(["考试倒计时", "全屏时钟", "自动任务"], settings.HomePage.VisibleDefaultCards.Value);
            Assert.Equal(["自动任务", "全屏投送"], settings.Tray.HomeCardKeys.Value);
            Assert.Equal(3, settings.HomePage.SchemaVersion.Value);
        }
    }

    [Fact]
    public void AccentsMatchPro5()
    {
        foreach (var item in Golden.Load("settings")["palettes"]!.AsArray())
        {
            Assert.True(Argb.TryParse((string?)item!["color"], out var color));
            var palette = AccentPalette.From(color);
            var dark = (bool)item["dark"]!;
            AssertClose((string)item["primary"]!, palette.Primary(dark));
            AssertClose((string)item["darker"]!, dark ? palette.Light1 : palette.Dark2);
        }
    }

    [Fact]
    public void CloseButtonColorsMatchPro5()
    {
        foreach (var item in Golden.Load("settings")["closeButtons"]!.AsArray())
        {
            Assert.True(Argb.TryParse((string?)item!["color"], out var color));
            var colors = CloseButtonColors.From(color);
            AssertClose((string)item["hover"]!, colors.Hover);
            AssertClose((string)item["pressed"]!, colors.Pressed);
            AssertClose((string)item["foreground"]!, colors.Foreground);
            Assert.Equal((string?)item["edge"], colors.Edge?.ToString());
        }
    }

    private static void AssertClose(string expected, Argb actual)
    {
        Assert.True(Argb.TryParse(expected, out var e));
        Assert.True(Math.Abs(e.R - actual.R) <= 1 && Math.Abs(e.G - actual.G) <= 1 && Math.Abs(e.B - actual.B) <= 1, $"{expected} != {actual}");
    }
}
