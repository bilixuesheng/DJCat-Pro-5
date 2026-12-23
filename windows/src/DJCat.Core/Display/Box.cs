namespace DJCat.Core.Display;

/// <summary>矩形，逻辑像素，原点是所在屏幕的左上角。</summary>
public readonly record struct Box(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;

    public Box MovedTo(double x, double y) => this with { X = x, Y = y };
    public Box Inflated(double by) => new(X - by, Y - by, Width + 2 * by, Height + 2 * by);
    public bool Contains(double x, double y) => x >= X && x < Right && y >= Y && y < Bottom;
}
