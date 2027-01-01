namespace DJCat.Core.AppStore;

/// <summary>应用市场的列表里放哪些应用、怎么排。搜索词都是小写的。</summary>
public static class StoreListing
{
    public static StoreApp[] Installed(IEnumerable<StoreApp> apps, string search) => [.. apps.Where(a => a.Installed is not null && a.Matches(search))];

    /// <summary>目录里的；<paramref name="recommended"/> 是只看推荐，按推荐的顺序。</summary>
    public static StoreApp[] Listed(IEnumerable<StoreApp> apps, string search, bool recommended)
    {
        var listed = apps.Where(a => a.IsListed && a.Matches(search));
        return [.. recommended ? listed.Where(a => a.IsRecommended).OrderBy(a => a.RecommendedOrder) : listed];
    }

    /// <summary>排几列：每张卡片至少 300 宽，窗口越宽列越多。</summary>
    /// <param name="width">卡片能用的宽度。</param>
    /// <param name="gap">两列之间空多少。</param>
    public static int Columns(double width, double gap) => Math.Max(1, (int)((width + gap) / (300 + gap)));
}
