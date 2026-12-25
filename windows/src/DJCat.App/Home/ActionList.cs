using DJCat.App.Shell;
using DJCat.Core.Home;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DJCat.App.Home;

/// <summary>编辑一个 Action Sequence：左边的把手拖动排序，点一行就改，右边删除。Custom Home Card 和自动任务共用。</summary>
internal sealed partial class ActionList : StackPanel
{
    private readonly Action<DialogPage> _open;
    private readonly SortPanel _rows = new() { ItemHeight = 60, Gap = 4 };
    private readonly Dictionary<UIElement, HomeAction> _actions = [];

    /// <param name="open">在对话框里打开一页。</param>
    public ActionList(Action<DialogPage> open, IEnumerable<HomeAction> actions)
    {
        _open = open;
        Spacing = 8;
        var add = new DropDownButton { Content = CardFace.Labeled("ADD", "添加动作"), HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(add, "添加动作");
        var kinds = new MenuFlyout();
        foreach (var kind in Enum.GetValues<ActionKind>())
        {
            var item = new MenuFlyoutItem { Text = HomeAction.LabelOf(kind), Icon = CardFace.Glyph(HomeAction.IconOf(kind), 16) };
            item.Click += (_, _) => _open(new ActionForm(new(HomeAction.NewId(), kind), "添加", action => Set([.. _rows.Items, Row(action)])).Page);
            kinds.Items.Add(item);
        }
        add.Flyout = kinds;
        Children.Add(new StackPanel
        {
            Children =
            {
                new TextBlock { Text = "动作列表", Style = (Style)Application.Current.Resources["BodyStrongTextStyle"] },
                new TextBlock { Text = "触摸正文可滚动；从每行动作左侧的手柄拖动排序。", TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["CardCaptionStyle"] },
            },
        });
        Children.Add(_rows);
        Children.Add(add);
        _rows.SetItems([.. actions.Select(Row)]);
        _rows.Sorted += () => Changed?.Invoke();
    }

    /// <summary>加了、改了、删了或者换了顺序。</summary>
    public event Action? Changed;

    public IEnumerable<HomeAction> Actions => _rows.Items.Select(row => _actions[row]);

    /// <summary>为什么还不能保存；null 是可以。</summary>
    public string? Problem() => _rows.Items.Count == 0 ? "至少添加一个动作" : Actions.Select(a => a.Problem()).FirstOrDefault(p => p is not null);

    private UIElement Row(HomeAction action)
    {
        var handle = new Border { Style = (Style)Application.Current.Resources["DragHandleStyle"], Child = CardFace.Glyph("MOVE", 16) };
        ToolTipService.SetToolTip(handle, "拖动调整动作顺序");
        var text = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = action.Label, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = action.Detail, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, MaxLines = 1, Style = (Style)Application.Current.Resources["CardCaptionStyle"] },
            },
        };
        var edit = new Button
        {
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new(0), Padding = new(8, 0, 12, 0), Margin = new(0, 4, 0, 4),
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = Columns(12, 1, CardFace.Glyph(HomeAction.IconOf(action.Kind), 20), text, CardFace.Glyph("EDIT", 14)),
        };
        AutomationProperties.SetName(edit, $"编辑动作：{action.Label}");
        ToolTipService.SetToolTip(edit, action.Detail);
        var delete = new Button { Width = 40, Height = 40, Padding = new(0), Content = CardFace.Glyph("DELETE", 16), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(delete, "删除动作");
        ToolTipService.SetToolTip(delete, "删除动作");
        var row = new Border { Style = (Style)Application.Current.Resources["CardPlateStyle"], Padding = new(0, 0, 8, 0), Child = Columns(4, 1, handle, edit, delete) };
        edit.Click += (_, _) => _open(new ActionForm(action, "保存", edited => Replace(row, Row(edited))).Page);
        delete.Click += (_, _) => Replace(row, null);
        _actions[row] = action;
        _rows.MakeDraggable(row, handle);
        return row;
    }

    private void Replace(UIElement old, UIElement? row)
    {
        _actions.Remove(old);
        Set([.. _rows.Items.Select(r => r == old ? row : r).OfType<UIElement>()]);
    }

    private void Set(UIElement[] rows)
    {
        _rows.SetItems(rows);
        Changed?.Invoke();
    }

    /// <summary>排成一行，第 <paramref name="wide"/> 个占满剩下的宽。</summary>
    private static Grid Columns(double spacing, int wide, params FrameworkElement[] cells)
    {
        var line = new Grid { ColumnSpacing = spacing };
        for (var i = 0; i < cells.Length; i++)
        {
            line.ColumnDefinitions.Add(new() { Width = i == wide ? new(1, GridUnitType.Star) : GridLength.Auto });
            Grid.SetColumn(cells[i], i);
            line.Children.Add(cells[i]);
        }
        return line;
    }
}
