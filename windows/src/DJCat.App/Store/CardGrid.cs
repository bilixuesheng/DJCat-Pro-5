using DJCat.Core.AppStore;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace DJCat.App.Store;

/// <summary>应用卡片按宽度排成几列，每张一样大。</summary>
public sealed partial class CardGrid : Panel
{
    private const double Gap = 12, RowHeight = 136;

    /// <summary>换成这些应用。还在的卡片接着用，焦点和按到一半的手指都不丢。</summary>
    internal void Fill(StoreApp[] apps, Func<StoreApp, StoreCard> create)
    {
        var old = Children.Cast<StoreCard>().ToDictionary(card => card.App.Id);
        StoreCard[] cards = [.. apps.Select(app =>
        {
            if (!old.TryGetValue(app.Id, out var card)) return create(app);
            card.Show(app);
            return card;
        })];
        Visibility = cards.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (Children.SequenceEqual(cards)) return;
        Children.Clear();
        foreach (var card in cards) Children.Add(card);
    }

    internal void ShowWork(int app)
    {
        foreach (var card in Children.Cast<StoreCard>().Where(card => card.App.Id == app)) card.ShowWork();
    }

    internal void ShowIcon(string address)
    {
        foreach (var card in Children.Cast<StoreCard>().Where(card => card.App.Icon == address)) card.ShowIcon();
    }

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
        var columns = StoreListing.Columns(available, Gap);
        return (columns, Math.Max(0, (available - (columns - 1) * Gap) / columns));
    }
}
