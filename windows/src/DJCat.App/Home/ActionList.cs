using DJCat.App.Shell;
using DJCat.Core.Home;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Home;

/// <summary>编辑一个 Action Sequence：左边的把手拖动排序，每一行能改能删。Custom Home Card 和自动任务共用。</summary>
internal sealed partial class ActionList : StackPanel
{
    private readonly PagedDialog _dialog;
    private readonly SortPanel _rows = new() { ItemHeight = 72, Gap = 8 };
    private readonly Dictionary<UIElement, HomeAction> _actions = [];

    public ActionList(PagedDialog dialog, IEnumerable<HomeAction> actions)
    {
        _dialog = dialog;
        Spacing = 8;
        var add = new Button { Content = CardFace.Labeled("ADD", "添加动作"), HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(add, "添加动作");
        add.Click += (_, _) => _dialog.Push(new ActionForm(null, action => _rows.SetItems([.. _rows.Items, Row(action)])).Page);
        Children.Add(_rows);
        Children.Add(add);
        _rows.SetItems([.. actions.Select(Row)]);
    }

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
        ToolTipService.SetToolTip(text, action.Detail);
        var line = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new() { Width = GridLength.Auto }, new(), new() { Width = GridLength.Auto }, new() { Width = GridLength.Auto } } };
        var row = new Border { Style = (Style)Application.Current.Resources["CardPlateStyle"], Padding = new(8, 0, 12, 0), Child = line };
        UIElement[] cells = [handle, text, Button("EDIT", "编辑动作", () => _dialog.Push(new ActionForm(action, edited => Replace(row, Row(edited))).Page)), Button("DELETE", "删除动作", () => Replace(row, null))];
        for (var i = 0; i < cells.Length; i++)
        {
            Grid.SetColumn((FrameworkElement)cells[i], i);
            line.Children.Add(cells[i]);
        }
        _actions[row] = action;
        _rows.MakeDraggable(row, handle);
        return row;
    }

    private void Replace(UIElement old, UIElement? row)
    {
        _rows.SetItems([.. _rows.Items.Select(r => r == old ? row : r).OfType<UIElement>()]);
        _actions.Remove(old);
    }

    private static Button Button(string icon, string name, Action click)
    {
        var button = new Button { Width = 40, Height = 40, Padding = new(0), Content = CardFace.Glyph(icon, 16), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(button, name);
        ToolTipService.SetToolTip(button, name);
        button.Click += (_, _) => click();
        return button;
    }
}
