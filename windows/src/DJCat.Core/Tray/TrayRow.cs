using DJCat.Core.Home;
using DJCat.Core.Settings;

namespace DJCat.Core.Tray;

/// <summary>Tray Menu 的一行。</summary>
public abstract record TrayRow
{
    public sealed record Home : TrayRow;
    public sealed record Quit : TrayRow;
    public sealed record Separator : TrayRow;

    /// <summary>一类任务的总开关，点一下就换。</summary>
    public sealed record Master(string Name, string OffIcon, Setting<bool> Switch) : TrayRow
    {
        public string Text => (Switch.Value ? "关闭" : "开启") + Name;
        public string Icon => Switch.Value ? "PAUSE" : OffIcon;
    }

    /// <summary>一张 Tray Card Shortcut。</summary>
    public sealed record Card(HomeCard Shortcut) : TrayRow;

    /// <summary>全部 Tray Card Shortcut 收在一个二级菜单里。</summary>
    public sealed record Cards(IReadOnlyList<HomeCard> Shortcuts) : TrayRow;

    /// <summary>照眼下的设置和主页，菜单有哪些行。真的菜单和设置里的预览都用它。</summary>
    public static IReadOnlyList<TrayRow> All(TraySettings tray, ScheduleSettings schedule, TrayShortcuts shortcuts)
    {
        List<TrayRow> rows = [new Home()];
        if (tray.ShowBroadcastAction.Value) rows.Add(new Master("定时播报", "PLAY", schedule.BroadcastTasksEnabled));
        if (tray.ShowHomeCardTaskAction.Value) rows.Add(new Master("自动任务", "HISTORY", schedule.HomeCardTasksEnabled));
        if (tray.ShowShutdownAction.Value) rows.Add(new Master("定时关机", "POWER_BUTTON", schedule.ShutdownTasksEnabled));
        if (shortcuts.Cards is { Count: > 0 } cards)
        {
            rows.Add(new Separator());
            if (tray.HomeCardsInSubmenu.Value) rows.Add(new Cards(cards));
            else rows.AddRange(cards.Select(c => new Card(c)));
        }
        rows.Add(new Separator());
        rows.Add(new Quit());
        return rows;
    }
}
