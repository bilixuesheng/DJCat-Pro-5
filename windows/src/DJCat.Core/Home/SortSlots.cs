using DJCat.Core.Display;

namespace DJCat.Core.Home;

/// <summary>
/// 可拖动排序的一片格子：从左到右放满一行再换行。拖着的那一格的中心落进哪个格子就占哪个格子；
/// 格子之间的缝隙就是防抖缓冲，所以判定只看当前位置，不记上一次和谁换过。
/// </summary>
public readonly record struct SortSlots(double Width, int Count, double ItemWidth, double ItemHeight, double Gap)
{
    public int Columns => Math.Max(1, (int)((Width + Gap) / (ItemWidth + Gap)));
    public int Rows => (Count + Columns - 1) / Columns;
    public double Height => Rows == 0 ? 0 : Rows * (ItemHeight + Gap) - Gap;

    public Box this[int index] => new(index % Columns * (ItemWidth + Gap), index / Columns * (ItemHeight + Gap), ItemWidth, ItemHeight);

    /// <summary>这一点落在第几格；缝隙里、空白处是 -1。</summary>
    public int IndexAt(double x, double y)
    {
        for (var i = 0; i < Count; i++)
        {
            var slot = this[i];
            if (x >= slot.X && x < slot.X + slot.Width && y >= slot.Y && y < slot.Y + slot.Height) return i;
        }
        return -1;
    }
}
