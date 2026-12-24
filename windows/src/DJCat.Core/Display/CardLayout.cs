namespace DJCat.Core.Display;

[Flags]
public enum Edges { None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8 }

/// <summary>Display Window 的卡片摆在屏幕的哪里、多大，以及拖动和缩放的规则。数值照 Pro 5。</summary>
public static class CardLayout
{
    public const double CornerRadius = 8, ButtonSize = 60;
    /// <summary>缩放的抓取范围：可见边框内侧 12，外侧 2。</summary>
    private const double GripInside = 12, GripOutside = 2;
    private const double MinimumWidth = 320, MinimumHeight = 160;

    /// <summary>窗口化的初始位置：工作区正中，长宽各一半。</summary>
    public static Box Windowed(Box work) => new(work.X + work.Width / 4, work.Y + work.Height / 4, work.Width / 2, work.Height / 2);

    /// <summary>考试倒计时和全屏时钟窗口化的初始位置：工作区正中，大小固定。</summary>
    public static Box WindowedTimer(Box work) => new(work.X + (work.Width - 600) / 2, work.Y + (work.Height - 190) / 2, 600, 190);

    /// <summary>收起后 Floating Button 的初始位置。</summary>
    public static Box FloatingButton(Box work, bool atLeft) =>
        new(atLeft ? work.X + 50 : work.Right - 150, work.Bottom - 150, ButtonSize, ButtonSize);

    /// <summary>这一点抓住的是卡片的哪条边或哪个角。圆角外的空白不算。</summary>
    public static Edges EdgesAt(Box card, double x, double y)
    {
        if (!InRounded(card.Inflated(GripOutside), CornerRadius + GripOutside, x, y) || InRounded(card.Inflated(-GripInside), 0, x, y)) return Edges.None;
        var edges = Edges.None;
        if (x < card.X + GripInside) edges |= Edges.Left;
        else if (x >= card.Right - GripInside) edges |= Edges.Right;
        if (y < card.Y + GripInside) edges |= Edges.Top;
        else if (y >= card.Bottom - GripInside) edges |= Edges.Bottom;
        return edges;
    }

    private static bool InRounded(Box box, double radius, double x, double y)
    {
        if (!box.Contains(x, y)) return false;
        var dx = Math.Max(0, Math.Max(box.X + radius - x, x - (box.Right - radius)));
        var dy = Math.Max(0, Math.Max(box.Y + radius - y, y - (box.Bottom - radius)));
        return dx * dx + dy * dy <= radius * radius || dx == 0 || dy == 0;
    }

    /// <summary>抓着 <paramref name="edges"/> 从 <paramref name="start"/> 拖了这么远之后的样子。到最小尺寸就停，对边不动。</summary>
    public static Box Resized(Box start, Edges edges, double dx, double dy)
    {
        var (left, top, right, bottom) = (start.X, start.Y, start.Right, start.Bottom);
        if (edges.HasFlag(Edges.Left)) left = Math.Min(left + dx, right - MinimumWidth);
        if (edges.HasFlag(Edges.Right)) right = Math.Max(right + dx, left + MinimumWidth);
        if (edges.HasFlag(Edges.Top)) top = Math.Min(top + dy, bottom - MinimumHeight);
        if (edges.HasFlag(Edges.Bottom)) bottom = Math.Max(bottom + dy, top + MinimumHeight);
        return new(left, top, right - left, bottom - top);
    }

    /// <summary>松手后至少有一块留在屏幕里，不会拖丢。</summary>
    public static Box KeptReachable(Box card, Box screen)
    {
        double keepX = Math.Min(80, card.Width), keepY = Math.Min(80, card.Height);
        return card.MovedTo(Math.Clamp(card.X, screen.X + keepX - card.Width, screen.Right - keepX), Math.Clamp(card.Y, screen.Y + keepY - card.Height, screen.Bottom - keepY));
    }
}
