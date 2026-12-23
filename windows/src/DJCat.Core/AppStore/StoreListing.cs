namespace DJCat.Core.AppStore;

/// <summary>应用市场的列表里放哪些应用、怎么排。搜索词都是小写的。</summary>
public static class StoreListing
{
    public const int PageSize = 6;

    public static StoreApp[] Installed(IEnumerable<StoreApp> apps, string search) => [.. apps.Where(a => a.Installed is not null && a.Matches(search))];

    /// <summary>目录里的；<paramref name="recommended"/> 是只看推荐，按推荐的顺序。</summary>
    public static StoreApp[] Listed(IEnumerable<StoreApp> apps, string search, bool recommended)
    {
        var listed = apps.Where(a => a.IsListed && a.Matches(search));
        return [.. recommended ? listed.Where(a => a.IsRecommended).OrderBy(a => a.RecommendedOrder) : listed];
    }

    public static int Pages(int count) => Math.Max(1, (count + PageSize - 1) / PageSize);

    /// <param name="width">卡片能用的宽度。</param>
    public static int Columns(double width) => width >= 900 ? 3 : width >= 640 ? 2 : 1;
}
