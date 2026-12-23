namespace DJCat.Core.Settings;

/// <summary>把更早的 Pro 5 留下的设置文件补成现在的样子；照 <c>cfg.py</c> 的 <c>migrateConfig()</c>。</summary>
public static class SettingsMigration
{
    private const int CurrentSchema = 3;

    public static void Run(AppSettings settings)
    {
        var look = settings.Personalization;
        if (!look.HasCustomThemeColor.IsStored) look.HasCustomThemeColor.Value = look.ThemeColorPreset.Value == ThemeColorPreset.Custom;

        var home = settings.HomePage;
        var version = home.SchemaVersion.Value;
        if (version >= CurrentSchema) return;
        foreach (var cards in (Setting<EquatableList<string>>[])[home.CardOrder, home.VisibleDefaultCards])
        {
            if (version < 1) Insert(cards, "全屏时钟", "考试倒计时");
            if (version < 2 && !cards.Value.Contains("自动任务")) Insert(cards, "定时任务", "定时播报");
        }
        foreach (var cards in (Setting<EquatableList<string>>[])[home.CardOrder, home.VisibleDefaultCards, settings.Tray.HomeCardKeys])
            cards.Value = new(cards.Value.Select(card => card == "定时任务" ? "自动任务" : card));
        home.SchemaVersion.Value = CurrentSchema;
    }

    private static void Insert(Setting<EquatableList<string>> cards, string card, string after)
    {
        var list = cards.Value.ToList();
        if (list.Contains(card)) return;
        var index = list.IndexOf(after);
        list.Insert(index < 0 ? list.Count : index + 1, card);
        cards.Value = new(list);
    }
}
