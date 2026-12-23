using DJCat.Core.Display;

namespace DJCat.Core.Tests;

public class CardLayoutTests
{
    private static readonly Box Card = new(100, 100, 600, 400);

    [Theory]
    [InlineData(400, 300, Edges.None)]                   // 正中
    [InlineData(105, 300, Edges.Left)]
    [InlineData(98.5, 300, Edges.Left)]                  // 边框外 2 像素以内
    [InlineData(97, 300, Edges.None)]
    [InlineData(695, 300, Edges.Right)]
    [InlineData(400, 101, Edges.Top)]
    [InlineData(400, 499, Edges.Bottom)]
    [InlineData(103, 103, Edges.Left | Edges.Top)]
    [InlineData(697, 497, Edges.Right | Edges.Bottom)]
    [InlineData(98.2, 98.2, Edges.None)]                 // 圆角外的空白
    [InlineData(113, 300, Edges.None)]                   // 12 像素以内才算
    public void OnlyTheVisibleBorderResizes(double x, double y, Edges expected) => Assert.Equal(expected, CardLayout.EdgesAt(Card, x, y));

    [Fact]
    public void ResizingKeepsTheOppositeSide()
    {
        Assert.Equal(new Box(150, 100, 550, 400), CardLayout.Resized(Card, Edges.Left, 50, 999));
        Assert.Equal(new Box(100, 100, 650, 450), CardLayout.Resized(Card, Edges.Right | Edges.Bottom, 50, 50));
        var smallest = CardLayout.Resized(Card, Edges.Left | Edges.Top, 9999, 9999);
        Assert.Equal((Card.Right, Card.Bottom), (smallest.Right, smallest.Bottom));
        Assert.True(smallest is { Width: > 100, Height: > 100 });
    }

    [Fact]
    public void StartsWhereProFiveDoes()
    {
        var work = new Box(0, 0, 1920, 1040);
        Assert.Equal(new Box(480, 260, 960, 520), CardLayout.Windowed(work));
        Assert.Equal(new Box(660, 425, 600, 190), CardLayout.WindowedTimer(work));
        Assert.Equal(new Box(1770, 890, 60, 60), CardLayout.FloatingButton(work, atLeft: false));
        Assert.Equal(new Box(50, 890, 60, 60), CardLayout.FloatingButton(work, atLeft: true));
    }

    [Fact]
    public void ACardDraggedOffScreenStaysReachable()
    {
        var screen = new Box(0, 0, 1920, 1080);
        var kept = CardLayout.KeptReachable(Card.MovedTo(5000, -5000), screen);
        Assert.Equal((1840, -320), (kept.X, kept.Y));
        Assert.Equal(Card, CardLayout.KeptReachable(Card, screen));
    }
}
