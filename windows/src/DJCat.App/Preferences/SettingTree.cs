using DJCat.App.Shell;
using DJCat.Core.Settings;
using DJCat.Core.Theming;
using DJCat.Platform;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Preferences;

/// <summary>设置页有哪些 Setting Section 和卡片，顺序、标题和说明照 Pro 5。还没做的功能不放卡片。</summary>
internal static class SettingTree
{
    public const string About = "关于";

    /// <param name="point">滚到根页上的这一行，描一圈边。</param>
    public static SettingSection Build(Services services, Notice notify, Action<SettingSection> point)
    {
        var settings = services.Settings;
        SettingSection? antiPopupBlock = null;
        var root = new SettingSection("设置").Own(_ => AntiPopupBlockCards.Tip(services.AntiPopupBlock, () => point(antiPopupBlock!)));
        AddProjection(root, services);
        AddCountdown(root, services);
        AddClock(root, services);
        TimeCards.AddTo(root, settings.Time, services.Clock, services.Sync);
        var personalization = root.Add(new("个性化", "BRUSH", "外观、字体、主页横幅、软件图标和系统托盘"));
        AddAppearance(personalization, services);
        FontCards.AddTo(personalization, services);
        AddBanner(personalization, services);
        TrayCards.AddTo(personalization, services, notify);
        SoftwareCards.AddTo(root, settings, services.Keeper, services.Relocation, notify);
        antiPopupBlock = AntiPopupBlockCards.AddTo(root, services.AntiPopupBlock, notify);
        root.Add(new(About, "INFO", "版本、支持和项目相关信息")).Cards(
            UpdateCard.For(services),
            new SettingItem("PROJECTOR", "了解作者", "发现更多 XUESHENG 的作品", _ => new HyperlinkButton { Content = "打开作者的个人空间", NavigateUri = new("https://space.bilibili.com/1956850051") }),
            Items.Button("CERTIFICATE", "开源许可证", "电教猫和它用到的开源组件的许可证", "打开", _ => ActionRunner.Open(Path.Combine(AppContext.BaseDirectory, "Assets", "licenses.txt"))));
        return root;
    }

    private static void AddProjection(SettingSection root, Services services)
    {
        var s = services.Settings.Projection;
        var section = root.Add(new("全屏投送", "FULL_SCREEN", "投送窗口、AI 整理、操作按钮和关闭行为"));
        section.Add(new SettingSection("背景", "PALETTE", "投送窗口的背景、颜色和缩放").Own(bindings => Previews.Projection(services, bindings)).Linked(Background(s, "跟随主题", "选择跟随主题、纯色或图片背景", "自定义投送背景", "选择全屏投送使用的本地背景图片")));
        AICards.AddTo(section, services.Settings.AIMarkdown);
        section.Heading("窗口与显示").Cards(
                Items.Toggle("APPLICATION", "显示任务栏", "全屏投送时显示任务栏，方便切换应用并避免 Windows 进入免打扰模式", s.ShowTaskbar),
                Items.Toggle("PIN", "全屏时置顶", "全屏投送窗口始终显示在最顶层", s.TopmostInFullscreen),
                Items.Toggle("PIN", "窗口化时置顶", "投送界面窗口化时始终显示在最顶层", s.TopmostInWindowed),
                Items.Choice("LAYOUT", "操作按钮位置", "设置全屏投送下方操作按钮的放置位置", s.ActionButtonPosition, (ButtonCorner.Left, "左下角"), (ButtonCorner.Right, "右下角")))
            .Heading("关闭行为").Cards(
                Items.Toggle("HOME", "关闭后显示主页面", "关闭全屏投送后显示软件主页面", s.ShowMainWindowAfterClose),
                Items.Toggle("QUESTION", "退出前询问", "关闭全屏投送前询问是否退出", s.ConfirmBeforeClose),
                Items.Toggle("HISTORY", "启动时恢复上次投送", "程序退出时投送未关闭，下次启动时自动恢复标题、内容和模式", s.RestoreAtStartup));
    }

    private static void AddCountdown(SettingSection root, Services services)
    {
        var s = services.Settings.Countdown;
        var section = root.Add(new("考试倒计时", "STOP_WATCH", "倒计时窗口、提醒和重置行为"));
        section.Add(new SettingSection("背景", "PALETTE", "倒计时窗口的背景、颜色和缩放").Own(bindings => Previews.Countdown(services, bindings)).Linked(Background(s, "默认黑色", "选择默认黑色、纯色或图片背景", "自定义倒计时背景", "选择考试倒计时使用的本地背景图片")));
        section.Heading("窗口与显示").Cards(
                Items.Toggle("APPLICATION", "显示任务栏", "全屏倒计时时显示任务栏，方便切换应用并避免 Windows 进入免打扰模式", s.ShowTaskbar),
                Items.Toggle("PIN", "全屏时置顶", "全屏倒计时窗口始终显示在最顶层", s.TopmostInFullscreen),
                Items.Toggle("PIN", "窗口化时置顶", "倒计时界面窗口化时始终显示在最顶层", s.TopmostInWindowed),
                Items.Choice("LAYOUT", "操作按钮位置", "设置考试倒计时下方操作按钮的放置位置", s.ActionButtonPosition, (ButtonCorner.Left, "左下角"), (ButtonCorner.Right, "右下角")))
            .Heading("关闭行为").Cards(
                Items.Toggle("HOME", "关闭后显示主页面", "关闭考试倒计时后显示软件主页面", s.ShowMainWindowAfterClose),
                Items.Toggle("QUESTION", "退出前询问", "关闭考试倒计时前询问是否退出", s.ConfirmBeforeClose),
                Items.Toggle("SYNC", "重置时间前询问", "重置考试倒计时时询问是否重新开始", s.ConfirmBeforeReset));
    }

    private static void AddClock(SettingSection root, Services services)
    {
        var s = services.Settings.Clock;
        var section = root.Add(new("全屏时钟", "SHIFTS", "时钟窗口、操作按钮和关闭行为"));
        section.Add(new SettingSection("背景", "PALETTE", "时钟窗口的背景、颜色和缩放").Own(bindings => Previews.Clock(services, bindings)).Linked(Background(s, "默认黑色", "选择默认黑色、纯色或图片背景", "自定义时钟背景", "选择全屏时钟使用的本地背景图片")));
        section.Heading("窗口与显示").Cards(
                Items.Toggle("APPLICATION", "显示任务栏", "全屏时钟显示时保留任务栏，方便切换应用并避免 Windows 进入免打扰模式", s.ShowTaskbar),
                Items.Toggle("COPY", "开启时默认窗口化", "打开全屏时钟时直接使用窗口化模式", s.StartWindowed),
                Items.Toggle("PIN", "全屏时置顶", "全屏时钟窗口始终显示在最顶层", s.TopmostInFullscreen),
                Items.Toggle("PIN", "窗口化时置顶", "时钟界面窗口化时始终显示在最顶层", s.TopmostInWindowed),
                Items.Choice("LAYOUT", "操作按钮位置", "设置全屏时钟下方操作按钮的放置位置", s.ActionButtonPosition, (ButtonCorner.Left, "左下角"), (ButtonCorner.Right, "右下角")))
            .Heading("关闭行为").Cards(
                Items.Toggle("HOME", "关闭后显示主页面", "关闭全屏时钟后显示软件主页面", s.ShowMainWindowAfterClose),
                Items.Toggle("QUESTION", "退出前询问", "关闭全屏时钟前询问是否退出", s.ConfirmBeforeClose));
    }

    /// <summary>展示窗口的背景：类型在前，只有用得上的几项跟在后面。</summary>
    private static SettingItem[] Background(DisplaySettings s, string themeText, string modeText, string imageTitle, string imageText) =>
    [
        Items.Choice("PHOTO", "背景类型", modeText, s.BackgroundMode, (BackgroundMode.Theme, themeText), (BackgroundMode.Solid, "纯色"), (BackgroundMode.Image, "图片")),
        Items.Color("PALETTE", "背景颜色", "纯色背景使用的颜色", s.BackgroundColor).When(s.BackgroundMode, mode => mode == BackgroundMode.Solid),
        Items.Image(imageTitle, imageText, s.BackgroundImagePath, () => s.BackgroundMode.Value = BackgroundMode.Image).When(s.BackgroundMode, mode => mode == BackgroundMode.Image),
        Items.Choice("ZOOM_IN", "图片缩放模式", "设置背景图片的缩放和对齐方式", s.BackgroundScale, Scales).When(s.BackgroundMode, mode => mode == BackgroundMode.Image),
    ];

    private static readonly (ImageScale, string)[] Scales = [(ImageScale.Stretch, "拉伸"), (ImageScale.CoverTop, "缩放(上)"), (ImageScale.CoverMiddle, "缩放(中)"), (ImageScale.CoverBottom, "缩放(下)")];

    private static void AddAppearance(SettingSection personalization, Services services)
    {
        var s = services.Settings.Personalization;
        personalization.Add(new SettingSection("外观", "PALETTE", "应用主题、主题色、窗口背景透明材质、窗口过渡动画、窗口标题和侧边栏入口")).Own(bindings => Previews.MainWindow(services, bindings)).Cards(
            Items.Choice("BRUSH", "应用主题", "更改应用程序的外观", s.ThemeMode, (ThemeMode.Light, "浅色"), (ThemeMode.Dark, "深色"), (ThemeMode.System, "跟随系统设置")),
            ThemeColor(s),
            Items.Choice("TRANSPARENT", "窗口背景透明材质", "设置窗口背景透明效果和透明材质", s.BackgroundEffect,
                (BackgroundEffect.Acrylic, "Acrylic"), (BackgroundEffect.Mica, "Mica"), (BackgroundEffect.MicaAlt, "MicaAlt"), (BackgroundEffect.Aero, "Aero"), (BackgroundEffect.None, "None")),
            Items.Toggle("BACK_TO_WINDOW", "窗口过渡动画", "全屏投送、考试倒计时和全屏时钟在全屏、窗口化和收起之间切换时播放动画", s.WindowTransition),
            Items.Text("APPLICATION", "自定义窗口标题", "设置主窗口标题，留空时使用默认标题", s.WindowTitle, Program.Title),
            Items.Toggle("HEART", "显示特别鸣谢入口", "在侧边栏底部显示特别鸣谢页面入口", s.ShowCreditsPage));
    }

    private static void AddBanner(SettingSection personalization, Services services)
    {
        var s = services.Settings.Banner;
        personalization.Add(new SettingSection("主页横幅", "PHOTO", "主页横幅的显示、图片、亮度和缩放")).Own(bindings => Previews.MainWindow(services, bindings)).Linked(
            Items.Toggle("PHOTO", "显示主页横幅", "在主页顶部显示海报横幅", s.ShowBanner),
            Items.Choice("IMAGE_EXPORT", "主页图片来源", "选择使用预设图片还是自定义图片", s.Image, image =>
                {
                    // 每张预设图配着合适的缩放方式，选了它就一起换。
                    if (image != BannerImage.Custom) s.Scale.Value = image == BannerImage.LuoXiaohei2 ? ImageScale.CoverBottom : ImageScale.CoverMiddle;
                },
                (BannerImage.School, "预设: 树人门"), (BannerImage.LuoXiaohei, "预设: 罗小黑"), (BannerImage.LuoXiaohei2, "预设: 罗小黑（2）"), (BannerImage.LuoXiaohei3, "预设: 罗小黑（3）"), (BannerImage.Custom, "自定义")).When(s.ShowBanner, on => on),
            Items.Image("自定义主页图片", "选择本地图片（需将主页图片来源设为“自定义”）", s.ImagePath, () => s.Image.Value = BannerImage.Custom).When(s.ShowBanner, on => on).When(s.Image, image => image == BannerImage.Custom),
            Items.Choice("ZOOM_IN", "横幅缩放模式", "调节背景图片的对齐和铺满方式", s.Scale, Scales).When(s.ShowBanner, on => on),
            Items.Percent("BRIGHTNESS", "主页横幅亮度", "调节横幅背景图片的亮度", s.Brightness).When(s.ShowBanner, on => on));
    }

    /// <summary>三种预设加自定义。没选过自定义颜色时点「自定义」就去选一个，取消了什么都不变。</summary>
    private static SettingItem ThemeColor(PersonalizationSettings s)
    {
        (ThemeColorPreset Preset, string Text, Argb Color)[] presets =
            [(ThemeColorPreset.TreeGreen, "预设: 树人绿", PersonalizationSettings.TreeGreen), (ThemeColorPreset.SystemBlue, "预设: 系统蓝", PersonalizationSettings.SystemBlue), (ThemeColorPreset.LuoXiaohei, "预设: 罗小黑", PersonalizationSettings.LuoXiaohei)];

        return new("PALETTE", "应用主题色", "设置软件的全局主题色", bindings =>
        {
            var swatch = Items.Swatch(s.ThemeColor);
            var name = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            void Refresh()
            {
                swatch.Background = Items.Brush(s.ThemeColor);
                name.Text = presets.FirstOrDefault(p => p.Preset == s.ThemeColorPreset.Value).Text ?? "自定义";
            }
            Refresh();
            bindings.Watch(s.ThemeColorPreset, _ => Refresh());
            bindings.Watch(s.CustomThemeColor, _ => Refresh());
            return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { swatch, name } };
        }, bindings =>
        {
            var rows = new StackPanel { Spacing = 8, Margin = new(32, 0, 0, 0) };
            var radios = new Dictionary<ThemeColorPreset, RadioButton>();
            foreach (var (preset, text, color) in presets) Row(preset, text, Items.Swatch(color)).Checked += (_, _) => s.ThemeColorPreset.Value = preset;

            var customSwatch = Items.Swatch(s.CustomThemeColor.Value);
            var pick = new Button { Content = "选择颜色", HorizontalAlignment = HorizontalAlignment.Right };
            var flyout = Items.PickColor(() => s.HasCustomThemeColor.Value ? s.CustomThemeColor.Value : s.ThemeColor, color =>
            {
                s.CustomThemeColor.Value = color;
                s.HasCustomThemeColor.Value = true;
                s.ThemeColorPreset.Value = ThemeColorPreset.Custom;
            });
            pick.Flyout = flyout;
            Row(ThemeColorPreset.Custom, "自定义", customSwatch, pick).Checked += (_, _) =>
            {
                if (s.HasCustomThemeColor.Value) s.ThemeColorPreset.Value = ThemeColorPreset.Custom;
                else if (s.ThemeColorPreset.Value != ThemeColorPreset.Custom) flyout.ShowAt(pick);
            };
            flyout.Closed += (_, _) => Refresh(); // 取消时「自定义」可能已经点上了，按设置复位
            Refresh();
            bindings.Watch(s.ThemeColorPreset, _ => Refresh());
            bindings.Watch(s.CustomThemeColor, _ => Refresh());
            bindings.Watch(s.HasCustomThemeColor, _ => Refresh());
            return rows;

            void Refresh()
            {
                radios[s.ThemeColorPreset.Value].IsChecked = true;
                customSwatch.Background = Items.Brush(s.CustomThemeColor.Value);
                customSwatch.Visibility = s.HasCustomThemeColor.Value ? Visibility.Visible : Visibility.Collapsed;
            }

            RadioButton Row(ThemeColorPreset preset, string text, Border swatch, FrameworkElement? action = null)
            {
                var radio = radios[preset] = new RadioButton { GroupName = "ThemeColor", Padding = new(8, 0, 0, 0), VerticalContentAlignment = VerticalAlignment.Center, Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }, swatch } } };
                AutomationProperties.SetName(radio, text);
                var row = new Grid { Children = { radio } };
                if (action is not null) row.Children.Add(action);
                rows.Children.Add(row);
                return radio;
            }
        });
    }
}
