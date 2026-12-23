namespace DJCat.Core.Theming;

/// <summary>
/// Corner Button 里关闭按钮的配色，取主题色原色。纯黑和纯白可能与背景同色，只有它们加一道反色的细边；
/// 调亮调暗对它们不起作用，悬停和按下用固定的灰阶。
/// </summary>
public readonly record struct CloseButtonColors(Argb Normal, Argb Hover, Argb Pressed, Argb Foreground, Argb? Edge)
{
    private static readonly Argb Black = new(0, 0, 0), White = new(255, 255, 255);

    public static CloseButtonColors From(Argb theme)
    {
        var color = theme with { A = 255 };
        if (color == Black) return new(color, new(0x1A, 0x1A, 0x1A), new(0x0F, 0x0F, 0x0F), White, new(110, 255, 255, 255));
        if (color == White) return new(color, new(0xF5, 0xF5, 0xF5), new(0xEC, 0xEC, 0xEC), Black, new(40, 0, 0, 0));
        var (h, s, v) = color.ToHsv();
        // 明度顶到头之后，剩下的靠降低饱和度来提亮，与 QColor.lighter() 相同。
        var lighter = v * 1.08;
        return new(color, Argb.FromHsv(h, s - Math.Max(0, lighter - 1), lighter), Argb.FromHsv(h, s, v / 1.08), White, null);
    }
}
