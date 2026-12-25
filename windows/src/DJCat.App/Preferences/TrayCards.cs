using DJCat.App.Home;
using DJCat.App.Shell;
using DJCat.Core.Settings;
using DJCat.Platform;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Preferences;

/// <summary>设置 › 个性化里的软件图标和系统托盘。</summary>
internal static class TrayCards
{
    public static void AddTo(SettingSection personalization, Services services, Notice notify)
    {
        var (app, tray) = (services.Settings.Personalization, services.Settings.Tray);
        personalization.Add(new("软件图标", "APPLICATION", "主窗口和启动页的图标，系统托盘默认跟随")).Own(bindings => Previews.AppIcon(services, bindings)).Linked(
            Items.Choice("APPLICATION", "软件图标", "选择默认图标或自定义软件图标", app.ApplicationIconSource, (ImageSource.Default, "默认"), (ImageSource.Custom, "自定义")),
            Picture("自定义软件图标", "选择主窗口和启动页使用的本地图标", app.ApplicationIconPath, app.ApplicationIconSource, notify));
        personalization.Add(new("系统托盘", "MENU", "托盘图标、提示文字、点击行为和托盘菜单"))
            .Own(bindings => Previews.Tray(services, bindings))
            .Heading("图标与提示").Linked(
                Items.Choice("APPLICATION", "托盘图标", "跟随软件图标，或单独为系统托盘选一张图片", tray.IconSource, (ImageSource.Default, "跟随软件图标"), (ImageSource.Custom, "自定义")),
                Picture("自定义托盘图标", "选择系统托盘和托盘菜单“主页”使用的本地图标", tray.IconPath, tray.IconSource, notify))
            .Cards(Items.Text("INFO", "托盘提示文字", "设置鼠标悬停在系统托盘图标上时显示的文字，留空时使用默认文本", app.TrayTooltip, Program.Name))
            .Heading("点击行为").Cards(
                Items.Choice("MENU", "左键单击", "选择打开主窗口或显示托盘菜单", tray.LeftClickAction, (TrayLeftClick.ShowWindow, "打开主窗口"), (TrayLeftClick.ShowMenu, "显示托盘菜单")))
            .Heading("托盘菜单").Cards(
                Items.Toggle("PLAY", "显示定时播报总开关", "在托盘菜单中开启或关闭定时播报总开关", tray.ShowBroadcastAction),
                Items.Toggle("HISTORY", "显示自动任务总开关", "在托盘菜单中开启或关闭自动任务总开关", tray.ShowHomeCardTaskAction),
                Items.Toggle("POWER_BUTTON", "显示定时关机总开关", "在托盘菜单中开启或关闭定时关机总开关", tray.ShowShutdownAction),
                Items.Toggle("FOLDER", "放入二级菜单", "将已选主页卡片统一收进“主页卡片”菜单", tray.HomeCardsInSubmenu))
            .Heading("主页卡片").Own(bindings => Shortcuts(services, bindings));
    }

    /// <summary>一张图标图片。先读一遍，读不了的当场说，不让它悄悄显示成默认的。</summary>
    private static SettingItem Picture(string title, string description, Setting<string> path, Setting<ImageSource> source, Notice notify) =>
        Items.Image(title, description, [".png", ".jpg", ".jpeg", ".bmp", ".webp", ".svg", ".ico"], async file =>
        {
            try { await Task.Run(() => IconImage.Read(file)); }
            catch (IOException e)
            {
                notify(InfoBarSeverity.Error, "这张图片不能当图标", e.Message);
                return;
            }
            path.Value = file;
        }).When(source, value => value == ImageSource.Custom);

    /// <summary>每张主页卡片一个开关，跟着主页增减。</summary>
    private static StackPanel Shortcuts(Services services, Bindings bindings)
    {
        var column = new StackPanel { Spacing = 4 };
        services.Board.Changed += Refresh;
        bindings.OnDispose(() => services.Board.Changed -= Refresh);
        Refresh();
        return column;

        void Refresh()
        {
            column.Children.Clear();
            foreach (var card in services.Board.Cards)
            {
                var (toggle, set) = Items.Switch(card.Title, on => services.Shortcuts.Set(card.Key, on));
                set(services.Shortcuts.Contains(card.Key));
                Add(new SettingCard(CardFace.Icon(card.Icon, services.Folder.HomeCardIcons, 16), card.Title, card.Description, toggle));
            }
            if (column.Children.Count == 0) Add(new SettingCard("INFO", "暂无主页卡片", "请先在主页添加或恢复卡片", null));
        }

        void Add(SettingCard card) => column.Children.Add(new Border { Style = (Style)Application.Current.Resources["CardPlateStyle"], Child = card });
    }
}
