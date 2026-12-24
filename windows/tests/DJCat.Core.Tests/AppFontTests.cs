using DJCat.Core.Settings;
using DJCat.Core.Theming;

namespace DJCat.Core.Tests;

public sealed class AppFontTests : IDisposable
{
    private const string Default = PersonalizationSettings.DefaultFont, System = PersonalizationSettings.SystemFont;

    private sealed class Fonts : IFontCollection
    {
        public InstalledFont System { get; set; } = new("Segoe UI", false, false);
        public bool Has(string name) => All().Any(f => f.Name == name);
        public IReadOnlyList<InstalledFont> All() => [new("Inter", false, false), new("KaiTi", true, false), new("Microsoft YaHei UI", true, false), new("Wingdings", false, true)];
    }

    private readonly TemporaryFolder _folder = new();
    private readonly SettingsFile _file;
    private readonly PersonalizationSettings _settings;
    private readonly Fonts _fonts = new();
    private readonly AppFont _font;

    public AppFontTests()
    {
        _file = new(Path.Combine(_folder.Path, "UserConfig.json"));
        _settings = new(_file, isWindows11: true);
        _font = new(_settings, _fonts);
    }

    public void Dispose()
    {
        _file.Dispose();
        _folder.Dispose();
    }

    [Theory]
    [InlineData(FontMode.Single, Default, Default, Default, AppFont.Automatic)]
    [InlineData(FontMode.LatinAndCjk, "Inter", Default, Default, AppFont.Automatic)] // 另一档的选择不起作用
    [InlineData(FontMode.Single, "Inter", Default, Default, "Inter, Microsoft YaHei UI")]
    [InlineData(FontMode.Single, "Gone", Default, Default, AppFont.Automatic)]
    [InlineData(FontMode.Single, System, Default, Default, "Segoe UI, Microsoft YaHei UI")]
    [InlineData(FontMode.Single, "Microsoft YaHei UI", Default, Default, "Microsoft YaHei UI")] // 只列一次
    [InlineData(FontMode.LatinAndCjk, Default, "Inter", "KaiTi", "Inter, KaiTi, Microsoft YaHei UI")]
    [InlineData(FontMode.LatinAndCjk, Default, Default, "KaiTi", "Segoe UI Variable, Segoe UI, KaiTi, Microsoft YaHei UI")]
    [InlineData(FontMode.LatinAndCjk, Default, "Inter", "Gone", "Inter, Microsoft YaHei UI")]
    [InlineData(FontMode.LatinAndCjk, Default, "Gone", "KaiTi", "Segoe UI Variable, Segoe UI, KaiTi, Microsoft YaHei UI")]
    public void LatinComesFirstAndTheDefaultChineseFontLast(FontMode mode, string app, string latin, string cjk, string families)
    {
        (_settings.AppFontMode.Value, _settings.AppFont.Value, _settings.LatinFont.Value, _settings.CjkFont.Value) = (mode, app, latin, cjk);
        Assert.Equal(families, _font.Families);
    }

    [Fact]
    public void TellsOnlyWhenTheFontsAreDifferent()
    {
        var changes = 0;
        _font.Changed += () => changes++;
        _settings.LatinFont.Value = "Inter"; // 现在用的是统一那一档
        _settings.AppFont.Value = "Gone";
        Assert.Equal(0, changes);
        _settings.AppFont.Value = "KaiTi";
        Assert.Equal(1, changes);
    }

    [Fact]
    public void PreviewsOneChoiceInTheModeThatShowsIt()
    {
        _settings.CjkFont.Value = "KaiTi";
        Assert.Equal("Inter, KaiTi, Microsoft YaHei UI", _font.With(FontSlot.Latin, "Inter"));
        Assert.Equal("Inter, Microsoft YaHei UI", _font.With(FontSlot.App, "Inter"));
        Assert.Equal(AppFont.Automatic, _font.Families);
    }

    [Fact]
    public void EachSlotOffersTheFontsThatCanShowInIt()
    {
        Assert.Equal([Default, System, "Inter", "KaiTi", "Microsoft YaHei UI", "Wingdings"], Values(FontSlot.App));
        Assert.Equal([Default, "KaiTi", "Microsoft YaHei UI"], Values(FontSlot.Cjk));
        Assert.Equal([Default, System, "Inter", "Wingdings"], Values(FontSlot.Latin));
        _fonts.System = new("Microsoft YaHei UI", true, false); // 系统字体含汉字，选了它中文字体就不起作用了
        Assert.Equal([Default, "Inter", "Wingdings"], Values(FontSlot.Latin));
        Assert.Contains(System, Values(FontSlot.App));

        IEnumerable<string> Values(FontSlot slot) => _font.Choices(slot).Select(c => c.Value);
    }

    [Fact]
    public void NamesAreWrittenInTheirOwnFontExceptSymbols()
    {
        var choices = _font.Choices(FontSlot.App).ToDictionary(c => c.Value);
        Assert.StartsWith("KaiTi,", choices["KaiTi"].Families);
        Assert.Equal(AppFont.Automatic, choices["Wingdings"].Families);
        Assert.Equal("跟随系统（Segoe UI）", choices[System].Text);
        Assert.Equal("Gone（未安装，正在使用默认）", _font.Describe("Gone"));
        Assert.Equal("KaiTi", _font.Describe("KaiTi"));
        Assert.Equal("默认", _font.Describe(Default));
    }
}

public sealed class SettingIndexTests
{
    [Fact]
    public void FindsByTitleAndNamesTheRouteOnlyWhenTitlesRepeat()
    {
        var shown = true;
        var index = new SettingIndex<int>([
            new("应用主题", "个性化 › 外观", 1, () => true), new("应用主题色", "个性化 › 外观", 2, () => true), new("显示任务栏", "全屏投送", 3, () => true),
            new("显示任务栏", "全屏时钟", 4, () => shown), new("主页横幅亮度", "个性化 › 主页横幅", 5, () => false), new("AI 整理风格", "全屏投送", 6, () => true),
        ]);
        Assert.Equal([("应用主题", 1), ("应用主题色", 2)], index.Find(" 主题 "));
        Assert.Equal([("全屏投送 › 显示任务栏", 3), ("全屏时钟 › 显示任务栏", 4)], index.Find("任务栏"));
        Assert.Equal([("AI 整理风格", 6)], index.Find("ai"));
        Assert.Empty(index.Find("亮度")); // 藏着的不给
        Assert.Empty(index.Find("  "));
        shown = false;
        Assert.Equal([("全屏投送 › 显示任务栏", 3)], index.Find("任务栏"));
    }

    [Fact]
    public void GivesEightAtMost()
    {
        var index = new SettingIndex<int>([.. Enumerable.Range(0, 20).Select(i => new IndexedSetting<int>($"设置 {i}", "", i, () => i != 0))]);
        Assert.Equal(Enumerable.Range(1, 8), index.Find("设置").Select(f => f.Card));
    }
}
