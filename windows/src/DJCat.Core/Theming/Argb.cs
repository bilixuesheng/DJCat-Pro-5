using System.Globalization;

namespace DJCat.Core.Theming;

/// <summary>一种颜色。设置文件里写成 Pro 5（Qt）的 <c>#aarrggbb</c>。</summary>
public readonly record struct Argb(byte A, byte R, byte G, byte B)
{
    public Argb(byte r, byte g, byte b) : this(255, r, g, b) { }

    public override string ToString() => $"#{A:x2}{R:x2}{G:x2}{B:x2}";

    /// <summary>认 <c>#rgb</c>、<c>#rrggbb</c> 和 <c>#aarrggbb</c>，与 QColor 相同。</summary>
    public static bool TryParse(string? text, out Argb color)
    {
        color = default;
        if (text is null || !text.StartsWith('#') || text.Length is not (4 or 7 or 9)) return false;
        if (!uint.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var n)) return false;
        color = text.Length switch
        {
            4 => new((byte)((n >> 8) * 17), (byte)((n >> 4 & 15) * 17), (byte)((n & 15) * 17)),
            7 => new((byte)(n >> 16), (byte)(n >> 8), (byte)n),
            _ => new((byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n),
        };
        return true;
    }

    /// <summary>色相、饱和度、明度，都在 0–1；灰色没有色相，记作 0。</summary>
    public (double H, double S, double V) ToHsv()
    {
        double r = R / 255.0, g = G / 255.0, b = B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), span = max - Math.Min(r, Math.Min(g, b));
        if (span == 0) return (0, 0, max);
        var h = max == r ? (g - b) / span : max == g ? 2 + (b - r) / span : 4 + (r - g) / span;
        return ((h < 0 ? h + 6 : h) / 6, span / max, max);
    }

    public static Argb FromHsv(double h, double s, double v)
    {
        (h, s, v) = (h * 6 % 6, Math.Clamp(s, 0, 1), Math.Clamp(v, 0, 1));
        var sector = (int)h;
        var f = h - sector;
        double p = v * (1 - s), q = v * (1 - s * f), t = v * (1 - s * (1 - f));
        var (r, g, b) = sector switch { 0 => (v, t, p), 1 => (q, v, p), 2 => (p, v, t), 3 => (p, q, v), 4 => (t, p, v), _ => (v, p, q) };
        return new(Byte(r), Byte(g), Byte(b));

        static byte Byte(double x) => (byte)Math.Round(x * 255, MidpointRounding.AwayFromZero);
    }
}
