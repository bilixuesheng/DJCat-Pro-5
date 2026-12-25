namespace DJCat.Core.Settings;

/// <summary>搜得到的一张 Setting Card。</summary>
/// <param name="Route">从最上一级到它所在的那一级，形如“全屏投送 › 背景”。</param>
/// <param name="IsShown">它现在出不出现；藏着的搜不到。</param>
public sealed record IndexedSetting<T>(string Title, string Route, T Card, Func<bool> IsShown);

/// <summary>设置搜索：按标题找，只给 Setting Suggestion，不动页面。</summary>
public sealed class SettingIndex<T>(IReadOnlyList<IndexedSetting<T>> cards)
{
    private const int Most = 8;

    // 三套窗口设置里有好些标题一字不差，只有重名的才补上完整路径。
    private readonly HashSet<string> _repeated = [.. cards.GroupBy(c => c.Title).Where(g => g.Count() > 1).Select(g => g.Key)];

    public IReadOnlyList<(string Text, T Card)> Find(string keyword)
    {
        keyword = keyword.Trim();
        return keyword.Length == 0 ? [] :
            [.. cards.Where(c => c.Title.Contains(keyword, StringComparison.OrdinalIgnoreCase) && c.IsShown()).Take(Most).Select(c => (_repeated.Contains(c.Title) ? $"{c.Route} › {c.Title}" : c.Title, c.Card))];
    }
}
