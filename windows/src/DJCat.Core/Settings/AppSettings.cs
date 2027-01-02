using DJCat.Core.Theming;

namespace DJCat.Core.Settings;

public enum ThemeMode { System, Light, Dark }
public enum BackgroundEffect { None, Mica, MicaAlt, Acrylic, Aero }
public enum ThemeColorPreset { TreeGreen, SystemBlue, LuoXiaohei, Custom }
public enum ImageSource { Default, Custom }
public enum FontMode { Single, LatinAndCjk }
public enum TrayLeftClick { ShowWindow, ShowMenu }
public enum BannerImage { School, LuoXiaohei, LuoXiaohei2, LuoXiaohei3, Custom }
public enum ImageScale { Stretch, CoverTop, CoverMiddle, CoverBottom }
public enum BackgroundMode { Theme, Solid, Image }
public enum ButtonCorner { Left, Right }
public enum TimeServer { Aliyun, Tencent, NationalTimeService, Microsoft, Custom }
public enum DisguiseMode { Auto, Manual }

/// <summary>
/// 全部设置，组名、名字、取值和默认值都照 Pro 5 的 <c>app/config/cfg.py</c>；<c>tests/golden/settings.json</c> 由 Pro 5 导出，两边对不上测试就不过。
/// 没带到 Pro 6 的只有 Experimental 组（Qt 专用的开发人员选项和显示帧率）、QFluentWidgets 组和 Pro 5 用来接收预览版的 ReceiveWinUIPreview，文件里已有的值留着不动。
/// </summary>
public sealed class AppSettings(SettingsFile file, bool isWindows11)
{
    public PersonalizationSettings Personalization { get; } = new(file, isWindows11);
    public TraySettings Tray { get; } = new(file);
    public BannerSettings Banner { get; } = new(file);
    public ProjectionSettings Projection { get; } = new(file);
    public AIMarkdownSettings AIMarkdown { get; } = new(file);
    public CountdownSettings Countdown { get; } = new(file);
    public ClockSettings Clock { get; } = new(file);
    public SoftwareSettings Software { get; } = new(file);
    public CompatibilitySettings Compatibility { get; } = new(file);
    public HomePageSettings HomePage { get; } = new(file);
    public AppStoreSettings AppStore { get; } = new(file);
    public ScheduleSettings Schedule { get; } = new(file);
    public TimeSettings Time { get; } = new(file);

    /// <summary>等改动落到盘上才返回。</summary>
    public void Flush() => file.Flush();
}

public sealed class PersonalizationSettings(SettingsFile file, bool isWindows11)
{
    private const string Group = "Personalization";
    public const string DefaultFont = "默认", SystemFont = "跟随系统";
    public static readonly Argb TreeGreen = new(49, 101, 49), SystemBlue = new(76, 194, 255), LuoXiaohei = new(0, 0, 0);

    public Setting<ThemeMode> ThemeMode { get; } = file.Choice(Group, "ThemeMode", Settings.ThemeMode.System,
        (Settings.ThemeMode.Light, "Light"), (Settings.ThemeMode.Dark, "Dark"), (Settings.ThemeMode.System, "System"));
    public Setting<BackgroundEffect> BackgroundEffect { get; } = file.Choice(Group, "BackgroundEffect", isWindows11 ? Settings.BackgroundEffect.Mica : Settings.BackgroundEffect.None,
        (Settings.BackgroundEffect.Acrylic, "Acrylic"), (Settings.BackgroundEffect.Mica, "Mica"), (Settings.BackgroundEffect.MicaAlt, "MicaAlt"), (Settings.BackgroundEffect.Aero, "Aero"), (Settings.BackgroundEffect.None, "None"));
    public Setting<ThemeColorPreset> ThemeColorPreset { get; } = file.Choice(Group, "ThemeColorPreset", Settings.ThemeColorPreset.TreeGreen,
        (Settings.ThemeColorPreset.TreeGreen, "树人绿"), (Settings.ThemeColorPreset.SystemBlue, "系统蓝"), (Settings.ThemeColorPreset.LuoXiaohei, "罗小黑"), (Settings.ThemeColorPreset.Custom, "自定义"));
    /// <summary>只存 Custom Theme Color，选预设时不动它；正在用的颜色见 <see cref="ThemeColor"/>。</summary>
    public Setting<Argb> CustomThemeColor { get; } = file.Color(Group, "CustomThemeColor", TreeGreen);
    /// <summary>有没有选过自定义颜色；没有这一项的旧设置文件按当时是不是选着“自定义”补上。</summary>
    public Setting<bool> HasCustomThemeColor { get; } = file.Flag(Group, "HasCustomThemeColor", false);
    public Setting<bool> WindowTransition { get; } = file.Flag(Group, "WindowTransition", true);
    public Setting<ImageSource> ApplicationIconSource { get; } = file.Choice(Group, "ApplicationIconSource", ImageSource.Default, (ImageSource.Default, "默认"), (ImageSource.Custom, "自定义"));
    public Setting<string> ApplicationIconPath { get; } = file.Text(Group, "ApplicationIconPath");
    public Setting<string> WindowTitle { get; } = file.Text(Group, "WindowTitle");
    public Setting<string> TrayTooltip { get; } = file.Text(Group, "TrayTooltip");
    public Setting<bool> ShowCreditsPage { get; } = file.Flag(Group, "ShowCreditsPage", true);
    public Setting<FontMode> AppFontMode { get; } = file.Choice(Group, "AppFontMode", FontMode.Single, (FontMode.Single, "统一"), (FontMode.LatinAndCjk, "中西文分开"));
    public Setting<string> AppFont { get; } = file.Text(Group, "AppFont", DefaultFont);
    public Setting<string> LatinFont { get; } = file.Text(Group, "LatinFont", DefaultFont);
    public Setting<string> CjkFont { get; } = file.Text(Group, "CjkFont", DefaultFont);

    public Argb ThemeColor => ThemeColorPreset.Value switch
    {
        Settings.ThemeColorPreset.TreeGreen => TreeGreen,
        Settings.ThemeColorPreset.SystemBlue => SystemBlue,
        Settings.ThemeColorPreset.LuoXiaohei => LuoXiaohei,
        _ => CustomThemeColor.Value,
    };
}

public sealed class TraySettings(SettingsFile file)
{
    private const string Group = "Tray";

    public Setting<ImageSource> IconSource { get; } = file.Choice(Group, "IconSource", ImageSource.Default, (ImageSource.Default, "跟随软件图标"), (ImageSource.Custom, "自定义"));
    public Setting<string> IconPath { get; } = file.Text(Group, "IconPath");
    public Setting<TrayLeftClick> LeftClickAction { get; } = file.Choice(Group, "LeftClickAction", TrayLeftClick.ShowWindow, (TrayLeftClick.ShowWindow, "ShowWindow"), (TrayLeftClick.ShowMenu, "ShowMenu"));
    public Setting<bool> ShowBroadcastAction { get; } = file.Flag(Group, "ShowBroadcastAction", true);
    public Setting<bool> ShowHomeCardTaskAction { get; } = file.Flag(Group, "ShowHomeCardTaskAction", true);
    public Setting<bool> ShowShutdownAction { get; } = file.Flag(Group, "ShowShutdownAction", true);
    public Setting<EquatableList<string>> HomeCardKeys { get; } = file.Texts(Group, "HomeCardKeys");
    public Setting<bool> HomeCardsInSubmenu { get; } = file.Flag(Group, "HomeCardsInSubmenu", false);
}

public sealed class BannerSettings(SettingsFile file)
{
    private const string Group = "Banner";
    internal static readonly (ImageScale, string)[] Scales = [(ImageScale.Stretch, "拉伸"), (ImageScale.CoverTop, "缩放(上)"), (ImageScale.CoverMiddle, "缩放(中)"), (ImageScale.CoverBottom, "缩放(下)")];

    public Setting<bool> ShowBanner { get; } = file.Flag(Group, "ShowBanner", true);
    public Setting<BannerImage> Image { get; } = file.Choice(Group, "BannerImageSource", BannerImage.LuoXiaohei,
        (BannerImage.School, "预设: 树人门"), (BannerImage.LuoXiaohei, "预设: 罗小黑"), (BannerImage.LuoXiaohei2, "预设: 罗小黑（2）"), (BannerImage.LuoXiaohei3, "预设: 罗小黑（3）"), (BannerImage.Custom, "自定义"));
    public Setting<string> ImagePath { get; } = file.Text(Group, "BannerImagePath");
    public Setting<int> Brightness { get; } = file.Whole(Group, "BannerBrightness", 100, 0, 100);
    public Setting<ImageScale> Scale { get; } = file.Choice(Group, "BannerScaleMode", ImageScale.CoverMiddle, Scales);
}

/// <summary>投送、考试倒计时和全屏时钟三种展示窗口共有的设置。</summary>
public abstract class DisplaySettings(SettingsFile file, string group)
{
    public Setting<bool> ShowTaskbar { get; } = file.Flag(group, "ShowTaskbar", true);
    public Setting<bool> TopmostInFullscreen { get; } = file.Flag(group, "TopmostInFullscreen", false);
    public Setting<bool> TopmostInWindowed { get; } = file.Flag(group, "TopmostInWindowed", true);
    public Setting<ButtonCorner> ActionButtonPosition { get; } = file.Choice(group, "ActionButtonPosition", ButtonCorner.Right, (ButtonCorner.Left, "左下角"), (ButtonCorner.Right, "右下角"));
    public Setting<bool> ShowMainWindowAfterClose { get; } = file.Flag(group, "ShowMainWindowAfterClose", true);
    public Setting<bool> ConfirmBeforeClose { get; } = file.Flag(group, "ConfirmBeforeClose", true);
    /// <summary>“主题色”是历史名称：投送跟随深浅主题，考试倒计时和全屏时钟一律黑底。</summary>
    public Setting<BackgroundMode> BackgroundMode { get; } = file.Choice(group, "BackgroundMode", Settings.BackgroundMode.Theme,
        (Settings.BackgroundMode.Theme, "主题色"), (Settings.BackgroundMode.Solid, "纯色"), (Settings.BackgroundMode.Image, "图片"));
    public Setting<Argb> BackgroundColor { get; } = file.Color(group, "BackgroundColor", PersonalizationSettings.TreeGreen);
    public Setting<string> BackgroundImagePath { get; } = file.Text(group, "BackgroundImagePath");
    public Setting<ImageScale> BackgroundScale { get; } = file.Choice(group, "BackgroundScaleMode", ImageScale.CoverMiddle, BannerSettings.Scales);
}

public sealed class ProjectionSettings(SettingsFile file) : DisplaySettings(file, "Broadcast")
{
    public Setting<bool> RestoreAtStartup { get; } = file.Flag("Broadcast", "RestoreAtStartup", false);
    public Setting<bool> MarkdownEnabled { get; } = file.Flag("Broadcast", "MarkdownEnabled", false);
    public Setting<bool> OrganizeMarkdown { get; } = file.Flag("Broadcast", "OrganizeMarkdownBeforeBroadcast", false);
    public Setting<string> Title { get; } = file.Text("Broadcast", "Title");
    /// <summary>Projection Snapshot。</summary>
    public Setting<Json> LastBroadcast { get; } = file.Structure("Broadcast", "LastBroadcast", "{}");
}

public sealed class CountdownSettings(SettingsFile file) : DisplaySettings(file, "Countdown")
{
    public Setting<bool> ConfirmBeforeReset { get; } = file.Flag("Countdown", "ConfirmBeforeReset", true);
}

public sealed class ClockSettings(SettingsFile file) : DisplaySettings(file, "FullscreenClock")
{
    public Setting<bool> StartWindowed { get; } = file.Flag("FullscreenClock", "StartWindowed", false);
}

public sealed class AIMarkdownSettings(SettingsFile file)
{
    public Setting<bool> CustomStyleEnabled { get; } = file.Flag("AIMarkdown", "CustomStyleEnabled", false);
    public Setting<string> CustomStyle { get; } = file.Text("AIMarkdown", "CustomStyle");
    public Setting<string> MachineCode { get; } = file.Text("AIMarkdown", "MachineCode");
}

public sealed class SoftwareSettings(SettingsFile file)
{
    public Setting<bool> AutoRun { get; } = file.Flag("Software", "AutoRun", false);
    public Setting<bool> CheckUpdateAtStartUp { get; } = file.Flag("Software", "CheckUpdateAtStartUp", true);
    /// <summary>主窗口上次的位置，<c>x,y,宽,高</c>。</summary>
    public Setting<string> Geometry { get; } = file.Text("Software", "Geometry", "0,0,0,0");
}

public sealed class CompatibilitySettings(SettingsFile file)
{
    private const string Group = "Compatibility";

    public Setting<bool> AntiPopupBlock { get; } = file.Flag(Group, "AntiPopupBlock", false);
    public Setting<string> DisguisedProductName { get; } = file.Text(Group, "DisguisedProductName", "DJCat Pro");
    public Setting<bool> AntiPopupBlockTipDismissed { get; } = file.Flag(Group, "AntiPopupBlockTipDismissed", false);
    public Setting<DisguiseMode> AntiPopupBlockMode { get; } = file.Choice(Group, "AntiPopupBlockMode", DisguiseMode.Auto, (DisguiseMode.Auto, "auto"), (DisguiseMode.Manual, "manual"));
    public Setting<int> AntiPopupBlockRotateDays { get; } = file.Whole(Group, "AntiPopupBlockRotateDays", 3, 1, 30);
    public Setting<string> AntiPopupBlockRotatedOn { get; } = file.Text(Group, "AntiPopupBlockRotatedOn");
    /// <summary>交给更新器改名了，还没见到改好的名字。Pro 5 没有这一项。</summary>
    public Setting<bool> AntiPopupBlockRenaming { get; } = file.Flag(Group, "AntiPopupBlockRenaming", false);
}

public sealed class HomePageSettings(SettingsFile file)
{
    private const string Group = "HomePage";
    public static readonly string[] DefaultCards = ["全屏投送", "考试倒计时", "全屏时钟", "定时播报", "自动任务", "定时关机"];

    public Setting<EquatableList<string>> CardOrder { get; } = file.Texts(Group, "CardOrder", DefaultCards);
    public Setting<EquatableList<string>> VisibleDefaultCards { get; } = file.Texts(Group, "VisibleDefaultCards", DefaultCards);
    public Setting<int> SchemaVersion { get; } = file.Whole(Group, "SchemaVersion", 0, 0, int.MaxValue);
    public Setting<Json> CustomCards { get; } = file.Structure(Group, "CustomCards", "[]");
    public Setting<Json> PinnedApplicationCards { get; } = file.Structure(Group, "PinnedApplicationCards", "[]");
}

public sealed class AppStoreSettings(SettingsFile file)
{
    /// <summary>空值表示默认的 Application Install Location，随 App Data Directory 走。</summary>
    public Setting<string> InstallLocation { get; } = file.Text("AppStore", "InstallLocation");
    public Setting<Json> Relocation { get; } = file.Structure("AppStore", "Relocation", "{}");
}

public sealed class ScheduleSettings(SettingsFile file)
{
    private const string Group = "Schedule";

    public Setting<Json> BroadcastTasks { get; } = file.Structure(Group, "Tasks", "[]");
    public Setting<Json> HomeCardTasks { get; } = file.Structure(Group, "HomeCardTasks", "[]");
    /// <summary>按任务 ID 记的运行状态，与任务列表分开存，执行一次不必改写任务列表。</summary>
    public Setting<Json> HomeCardTaskState { get; } = file.Structure(Group, "HomeCardTaskState", "{}");
    public Setting<Json> ShutdownTasks { get; } = file.Structure(Group, "ShutdownTasks", "[]");
    public Setting<bool> BroadcastTasksEnabled { get; } = file.Flag(Group, "BroadcastTasksEnabled", true);
    public Setting<bool> HomeCardTasksEnabled { get; } = file.Flag(Group, "HomeCardTasksEnabled", true);
    public Setting<bool> ShutdownTasksEnabled { get; } = file.Flag(Group, "ShutdownTasksEnabled", true);
}

public sealed class TimeSettings(SettingsFile file)
{
    private const string Group = "Time";
    public const double Limit = 999999.9;

    public Setting<bool> SyncEnabled { get; } = file.Flag(Group, "SyncEnabled", true);
    public Setting<TimeServer> Server { get; } = file.Choice(Group, "Server", TimeServer.Aliyun,
        (TimeServer.Aliyun, "阿里云"), (TimeServer.Tencent, "腾讯云"), (TimeServer.NationalTimeService, "国家授时中心"), (TimeServer.Microsoft, "微软"), (TimeServer.Custom, "自定义"));
    public Setting<string> CustomServer { get; } = file.Text(Group, "CustomServer");
    public Setting<bool> OffsetEnabled { get; } = file.Flag(Group, "OffsetEnabled", false);
    /// <summary><see cref="OffsetDate"/> 那一天的 Time Offset；开着 Daily Drift 时，之后每过一天再加一次 <see cref="DailyDrift"/>。</summary>
    public Setting<double> Offset { get; } = file.Seconds(Group, "Offset", 3, Limit);
    public Setting<string> OffsetDate { get; } = file.Text(Group, "OffsetDate");
    public Setting<bool> DailyDriftEnabled { get; } = file.Flag(Group, "DailyDriftEnabled", false);
    public Setting<double> DailyDrift { get; } = file.Seconds(Group, "DailyDrift", 1, Limit);
    public Setting<EquatableList<string>> OffsetExemptions { get; } = file.Texts(Group, "OffsetExemptions");
}
