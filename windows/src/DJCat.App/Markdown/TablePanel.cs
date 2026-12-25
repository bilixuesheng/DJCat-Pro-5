using DJCat.Core.Markdown;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace DJCat.App.Markdown;

/// <summary>一张表：铺满正文的宽度，放不下时宽的列换行。每格画自己的左边和上边，最右和最下的边由外面的框画。</summary>
internal sealed partial class TablePanel : Panel
{
    private readonly int _columns;
    private double[] _natural = [], _lefts = [], _heights = [];

    public TablePanel(TableBlock table, MarkdownLook look, Brush? tint)
    {
        _columns = table.Aligns.Length;
        foreach (var (row, at) in table.Rows.Select((r, i) => (r, i)))
            foreach (var (runs, align) in row.Zip(table.Aligns))
            {
                var text = look.Text(runs, brush: tint, weight: at == 0 ? FontWeights.SemiBold : null);
                text.TextAlignment = align switch { ColumnAlign.Center => TextAlignment.Center, ColumnAlign.Right => TextAlignment.Right, _ => TextAlignment.Left };
                text.VerticalAlignment = VerticalAlignment.Center;
                Children.Add(new Border { BorderBrush = look.Border, BorderThickness = new(1, 1, 0, 0), Padding = new(13, 6, 13, 6), Background = at % 2 == 0 ? look.RowFill : null, Child = text });
            }
    }

    protected override Size MeasureOverride(Size available)
    {
        if (_natural.Length == 0) // 不换行时要多宽只量一次
        {
            _natural = new double[_columns];
            foreach (var (cell, i) in Children.Select((c, i) => (c, i)))
            {
                cell.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
                _natural[i % _columns] = Math.Max(_natural[i % _columns], Math.Ceiling(cell.DesiredSize.Width));
            }
        }
        var width = double.IsInfinity(available.Width) ? _natural.Sum() : available.Width;
        var scale = XamlRoot?.RasterizationScale ?? 1;
        _lefts = new double[_columns + 1];
        var x = 0.0;
        foreach (var (column, i) in TableColumns.Fit(_natural, width).Select((w, i) => (w, i))) _lefts[i + 1] = Math.Round((x += column) * scale) / scale; // 落在整像素上，格子之间不留缝
        _heights = new double[Children.Count / _columns];
        foreach (var (cell, i) in Children.Select((c, i) => (c, i)))
        {
            cell.Measure(new(_lefts[i % _columns + 1] - _lefts[i % _columns], double.PositiveInfinity));
            _heights[i / _columns] = Math.Max(_heights[i / _columns], cell.DesiredSize.Height);
        }
        return new(width, _heights.Sum());
    }

    protected override Size ArrangeOverride(Size final)
    {
        var top = 0.0;
        foreach (var (height, row) in _heights.Select((h, i) => (h, i)))
        {
            for (var i = 0; i < _columns; i++) Children[row * _columns + i].Arrange(new(_lefts[i], top, _lefts[i + 1] - _lefts[i], height));
            top += height;
        }
        return final;
    }
}
