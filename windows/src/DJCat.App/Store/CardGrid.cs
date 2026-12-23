using DJCat.Core.AppStore;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace DJCat.App.Store;

/// <summary>应用卡片按宽度排成一到三列，每张一样大。</summary>
public sealed partial class CardGrid : Panel
{
    private const double Gap = 12, RowHeight = 168;

    protected override Size MeasureOverride(Size available)
    {
        var (columns, width) = Columns(available.Width);
        foreach (var card in Children) card.Measure(new(width, RowHeight));
        var rows = (Children.Count + columns - 1) / columns;
        return new(available.Width, Math.Max(0, rows * (RowHeight + Gap) - Gap));
    }

    protected override Size ArrangeOverride(Size size)
    {
        var (columns, width) = Columns(size.Width);
        for (var i = 0; i < Children.Count; i++) Children[i].Arrange(new(i % columns * (width + Gap), i / columns * (RowHeight + Gap), width, RowHeight));
        return size;
    }

    private static (int Columns, double Width) Columns(double available)
    {
        var columns = StoreListing.Columns(available);
        return (columns, Math.Max(0, (available - (columns - 1) * Gap) / columns));
    }
}
