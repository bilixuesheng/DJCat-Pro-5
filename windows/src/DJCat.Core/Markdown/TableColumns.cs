namespace DJCat.Core.Markdown;

/// <summary>表格各列分到多宽。</summary>
public static class TableColumns
{
    /// <param name="natural">每列不换行时要多宽。</param>
    /// <returns>放得下就平分剩下的地方、铺满一行；放不下时窄的列保持原样，宽的列平分剩下的地方，里面的字换行。</returns>
    public static double[] Fit(IReadOnlyList<double> natural, double available)
    {
        var spare = available - natural.Sum();
        if (spare >= 0) return natural.Select(w => w + spare / natural.Count).ToArray();
        var widths = new double[natural.Count];
        var (left, columns) = (available, natural.Count);
        foreach (var (width, at) in natural.Select((w, i) => (w, i)).OrderBy(c => c.w)) // 从最窄的开始，每列至多拿剩下的平均数
        {
            widths[at] = Math.Min(width, left / columns);
            left -= widths[at];
            columns--;
        }
        return widths;
    }
}
