using DJCat.Core.Home;
using DJCat.Core.Settings;

namespace DJCat.Core.Tray;

/// <summary>哪些主页卡片放进了托盘菜单。顺序跟着主页走；卡片从主页移除了，这里也跟着忘掉。</summary>
public sealed class TrayShortcuts
{
    private readonly Setting<EquatableList<string>> _keys;
    private readonly HomeBoard _board;

    public TrayShortcuts(TraySettings settings, HomeBoard board)
    {
        (_keys, _board) = (settings.HomeCardKeys, board);
        board.Changed += () => Keep(_keys.Value);
        Keep(_keys.Value);
    }

    public IReadOnlyList<HomeCard> Cards => [.. _board.Cards.Where(c => Contains(c.Key))];

    public bool Contains(string card) => _keys.Value.Contains(card);

    public void Set(string card, bool on) => Keep(on ? _keys.Value.Append(card) : _keys.Value.Where(k => k != card));

    private void Keep(IEnumerable<string> keys)
    {
        var kept = keys.ToHashSet();
        _keys.Value = new(_board.Cards.Select(c => c.Key).Where(kept.Contains));
    }
}
