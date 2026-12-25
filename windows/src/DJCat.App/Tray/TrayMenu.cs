using System.Drawing;
using DJCat.App.Display;
using DJCat.App.Home;
using DJCat.App.Shell;
using DJCat.Core.Home;
using DJCat.Core.Settings;
using DJCat.Core.Tray;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace DJCat.App.Tray;

/// <summary>Tray Menu：WinUI 自己的菜单，从一扇看不见的窗口上弹出来，每次打开时新建。</summary>
internal sealed class TrayMenu(AppSettings settings, TrayShortcuts shortcuts, AppIcons icons, Theme theme, string cardIcons)
{
    private FlyoutBase? _open;

    public event Action? HomeChosen;
    public event Action<HomeCard>? CardChosen;
    public event Action? QuitChosen;

    /// <param name="at">屏幕上的位置，菜单从这里往屏幕中间展开。</param>
    public void Show(Point at)
    {
        _open?.Hide(); // 手指点任务栏时，开着的菜单不会自己收起来
        var root = new UserControl();
        var stage = new Stage("托盘菜单", root, theme, at);
        // 点在任务栏上时让到任务栏外面，菜单不盖住它。
        var (x, y) = stage.Frame.FromScreen(at);
        var work = stage.Frame.Work;
        (x, y) = (Math.Clamp(x, work.X, work.Right), Math.Clamp(y, work.Y, work.Bottom));
        stage.Frame.Clip(new(x, y, 1, 1)); // 别的地方照样点得到后面的窗口

        TrayRow? chosen = null;
        var (closed, finished) = (false, false);
        var look = new Style(typeof(MenuFlyoutPresenter)) { BasedOn = (Style)Application.Current.Resources["TrayMenuStyle"] };
        if (DesktopAcrylicController.IsSupported()) look.Setters.Add(new Setter(MenuFlyoutPresenter.SystemBackdropProperty, new ThinAcrylic())); // 二级菜单也照这个样式来
        var menu = new MenuFlyout { ShouldConstrainToRootBounds = false, MenuFlyoutPresenterStyle = look };
        foreach (var item in Items(TrayRow.All(settings.Tray, settings.Schedule, shortcuts), icons, cardIcons, row =>
        {
            chosen = row;
            if (closed) stage.Window.DispatcherQueue.TryEnqueue(Finish);
        })) menu.Items.Add(item);
        // 没有收起动画时（系统关了动画，或者还没展开完就点了）先报关闭、后报点了哪一行，所以没点过的多等一会儿。
        menu.Closed += (_, _) =>
        {
            closed = true;
            if (_open == menu) _open = null;
            if (chosen is not null) stage.Window.DispatcherQueue.TryEnqueue(Finish);
            else Ticker.After(TimeSpan.FromMilliseconds(500), Finish);
        };
        stage.Window.Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated) menu.Hide();
        };
        root.Loaded += (_, _) => menu.ShowAt(root, new FlyoutShowOptions
        {
            Position = new(x, y), Placement = y > work.Y + work.Height / 2 ? FlyoutPlacementMode.TopEdgeAlignedLeft : FlyoutPlacementMode.BottomEdgeAlignedLeft,
        });
        _open = menu;
        stage.Frame.Show(activate: true);

        void Finish()
        {
            if (finished) return;
            finished = true;
            if (chosen is not (null or TrayRow.Quit)) Choose(chosen); // 先打开要看的窗口再关这一扇，焦点才不会落到别的程序上
            stage.Dispose();
            if (chosen is TrayRow.Quit) Choose(chosen);
        }
    }

    private void Choose(TrayRow row)
    {
        switch (row)
        {
            case TrayRow.Home: HomeChosen?.Invoke(); break;
            case TrayRow.Quit: QuitChosen?.Invoke(); break;
            case TrayRow.Card card: CardChosen?.Invoke(card.Shortcut); break;
            case TrayRow.Master { Switch: var master }: master.Value = !master.Value; break;
        }
    }

    /// <summary>菜单里的各行；设置里的预览也用它画。</summary>
    /// <param name="cardIcons">主页卡片自定义图标所在的文件夹。</param>
    public static IEnumerable<MenuFlyoutItemBase> Items(IEnumerable<TrayRow> rows, AppIcons icons, string cardIcons, Action<TrayRow>? chosen)
    {
        return rows.Select(Item);

        MenuFlyoutItemBase Item(TrayRow row)
        {
            switch (row)
            {
                case TrayRow.Separator: return new MenuFlyoutSeparator { Style = Look("TraySeparatorStyle") };
                case TrayRow.Home: return Line("主页", new ImageIcon { Source = ImageFile.Load(icons.TrayHome, 14) }, row);
                case TrayRow.Quit: return Line("退出程序", CardFace.Glyph("CLOSE", 14), row);
                case TrayRow.Master master: return Line(master.Text, CardFace.Glyph(master.Icon, 14), row);
                case TrayRow.Card { Shortcut: var card }: return Line(card.Title, Icon(card.Icon), row);
                case TrayRow.Cards { Shortcuts: var cards }:
                    var more = new MenuFlyoutSubItem { Text = "主页卡片", Icon = CardFace.Glyph("HOME", 14), Style = Look("TraySubItemStyle") };
                    foreach (var card in cards) more.Items.Add(Line(card.Title, Icon(card.Icon), new TrayRow.Card(card)));
                    return more;
                default: throw new ArgumentOutOfRangeException(nameof(row));
            }
        }

        IconElement Icon(CardIcon icon) => icon.PathIn(cardIcons) is { } path && File.Exists(path) ? new ImageIcon { Source = ImageFile.Load(path, 14) } : CardFace.Glyph(icon.Name, 14);

        Style Look(string name) => (Style)Application.Current.Resources[name];

        MenuFlyoutItem Line(string text, IconElement icon, TrayRow row)
        {
            var item = new MenuFlyoutItem { Text = text, Icon = icon, Style = Look("TrayItemStyle") };
            item.Click += (_, _) => chosen?.Invoke(row);
            return item;
        }
    }
}
