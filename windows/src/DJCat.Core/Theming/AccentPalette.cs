namespace DJCat.Core.Theming;

/// <summary>
/// 从 Theme Color 推导出 WinUI 的七档强调色。推导照 Pro 5 的 QFluentWidgets：浅色主题直接用主题色，深色主题提亮
/// （罗小黑的纯黑因此显示为白色）。WinUI 的控件在浅色主题填充 <see cref="Dark1"/>、深色主题填充 <see cref="Light2"/>，
/// 所以这两档就是两种主题下的主色，按钮的颜色和 Pro 5 一样。
/// </summary>
public sealed record AccentPalette(Argb Accent, Argb Light1, Argb Light2, Argb Light3, Argb Dark1, Argb Dark2, Argb Dark3)
{
    public static AccentPalette From(Argb theme)
    {
        var (h, s, v) = theme.ToHsv();
        var bright = s * 0.84;
        return new(
            theme,
            Light1: Argb.FromHsv(h, bright, 0.9),
            Light2: Argb.FromHsv(h, bright, 1),
            Light3: Argb.FromHsv(h, bright * 0.78, 1),
            Dark1: new(theme.R, theme.G, theme.B),
            Dark2: Argb.FromHsv(h, s, v * 0.75),
            Dark3: Argb.FromHsv(h, s * 1.05, v * 0.5));
    }

    /// <summary>这种主题下的主色：Pro 5 的 <c>themeColor()</c>。</summary>
    public Argb Primary(bool dark) => dark ? Light2 : Dark1;
}
