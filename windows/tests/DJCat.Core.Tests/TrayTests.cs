using DJCat.Core.Home;
using DJCat.Core.Settings;
using DJCat.Core.Tray;

namespace DJCat.Core.Tests;

public sealed class TrayTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly AppSettings _settings;

    public TrayTests() => _settings = new(new SettingsFile(Path.Combine(_folder.Path, "UserConfig.json")), isWindows11: true);

    public void Dispose() => _folder.Dispose();

    private (HomeBoard Board, TrayShortcuts Shortcuts) Start()
    {
        var board = new HomeBoard(_settings.HomePage);
        return (board, new(_settings.Tray, board));
    }

    private string Menu(TrayShortcuts shortcuts) => string.Join(" ", TrayRow.All(_settings.Tray, _settings.Schedule, shortcuts).Select(row => row switch
    {
        TrayRow.Home => "主页",
        TrayRow.Quit => "退出程序",
        TrayRow.Separator => "|",
        TrayRow.Master master => $"{master.Text}[{master.Icon}]",
        TrayRow.Card card => card.Shortcut.Title,
        TrayRow.Cards cards => $"主页卡片({string.Join(",", cards.Shortcuts.Select(c => c.Title))})",
        _ => "?",
    }));

    [Fact]
    public void TheDefaultMenuTurnsTasksOffAndOn()
    {
        var (_, shortcuts) = Start();
        Assert.Equal("主页 关闭定时播报[PAUSE] 关闭自动任务[PAUSE] 关闭定时关机[PAUSE] | 退出程序", Menu(shortcuts));
        _settings.Schedule.HomeCardTasksEnabled.Value = false;
        _settings.Tray.ShowShutdownAction.Value = false;
        Assert.Equal("主页 关闭定时播报[PAUSE] 开启自动任务[HISTORY] | 退出程序", Menu(shortcuts));
    }

    [Fact]
    public void ShortcutsFollowTheHomePage()
    {
        var (board, shortcuts) = Start();
        _settings.Tray.ShowBroadcastAction.Value = _settings.Tray.ShowHomeCardTaskAction.Value = _settings.Tray.ShowShutdownAction.Value = false;
        shortcuts.Set("考试倒计时", true);
        shortcuts.Set("全屏投送", true);
        Assert.Equal("主页 | 全屏投送 考试倒计时 | 退出程序", Menu(shortcuts));
        board.Arrange(["考试倒计时", "全屏时钟", "全屏投送", "定时播报", "自动任务", "定时关机"]);
        _settings.Tray.HomeCardsInSubmenu.Value = true;
        Assert.Equal("主页 | 主页卡片(考试倒计时,全屏投送) | 退出程序", Menu(shortcuts));
        Assert.Equal(["考试倒计时", "全屏投送"], _settings.Tray.HomeCardKeys.Value);

        board.Remove("全屏投送");
        board.Restore("全屏投送");
        Assert.False(shortcuts.Contains("全屏投送"));
        shortcuts.Set("考试倒计时", false);
        Assert.Equal("主页 | 退出程序", Menu(shortcuts));
    }

    [Fact]
    public void ShortcutsToCardsThatAreGoneAreForgottenAtStartup()
    {
        _settings.Tray.HomeCardKeys.Value = new(["app:7:0", "全屏时钟", "custom:没了"]);
        var (_, shortcuts) = Start();
        Assert.Equal(["全屏时钟"], _settings.Tray.HomeCardKeys.Value);
        Assert.True(shortcuts.Contains("全屏时钟"));
    }

    [Fact]
    public void TheTrayIconFollowsTheAppIconUntilItHasItsOwn()
    {
        var icons = new AppIcons(_settings.Personalization, _settings.Tray, "assets");
        var changes = 0;
        icons.Changed += () => changes++;
        string logo = Path.Combine("assets", "logo.ico"), mine = Path.Combine(_folder.Path, "mine.png"), tray = Path.Combine(_folder.Path, "tray.png");
        Assert.Equal((logo, logo, Path.Combine("assets", "logo_cat.png")), (icons.App, icons.Tray, icons.TrayHome));
        File.WriteAllText(mine, "");
        File.WriteAllText(tray, "");

        _settings.Personalization.ApplicationIconPath.Value = mine;
        _settings.Personalization.ApplicationIconSource.Value = ImageSource.Custom;
        Assert.Equal((mine, mine, mine), (icons.App, icons.Tray, icons.TrayHome));
        _settings.Tray.IconPath.Value = tray;
        _settings.Tray.IconSource.Value = ImageSource.Custom;
        Assert.Equal((mine, tray, tray), (icons.App, icons.Tray, icons.TrayHome));
        Assert.Equal(4, changes);

        File.Delete(tray);
        Assert.Equal((mine, mine, mine), (icons.App, icons.Tray, icons.TrayHome));
        File.Delete(mine);
        Assert.Equal(logo, icons.Tray);
    }
}
