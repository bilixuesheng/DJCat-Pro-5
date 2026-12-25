using DJCat.App.Preferences;
using DJCat.App.Shell;
using DJCat.Core.Schedule;
using DJCat.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace DJCat.App.Schedule;

/// <summary>一条任务的表单，一行一项，分成“什么时候”和“做什么”。新建对话框里每行各成一张卡，展开的任务里只画分割线。</summary>
internal abstract class TaskForm<T> where T : ScheduledTask
{
    protected const string EveryWeek = "选择在一周中的哪几天执行";
    private static readonly string[] DayNames = ["一", "二", "三", "四", "五", "六", "日"];
    private readonly List<(FrameworkElement Content, Func<bool> Applies, bool IsHeading)> _rows = [];
    private readonly List<(Border Row, Func<bool> Applies)> _laid = [];
    private bool _ready;

    /// <summary>用户改了什么。</summary>
    public event Action? Edited;

    /// <summary>表单现在的内容。</summary>
    public abstract T Value { get; }

    /// <summary>还不能添加的原因；能就是空的。</summary>
    public virtual string? Problem => null;

    /// <summary>表单里显示的东西在外面变了。</summary>
    public virtual void Renew() { }

    /// <summary>排成一列；只叫一次。</summary>
    /// <param name="rowStyle">每一行外面那层的样式。</param>
    public StackPanel Lay(string rowStyle, double spacing)
    {
        var column = new StackPanel { Spacing = spacing };
        foreach (var (content, applies, isHeading) in _rows)
        {
            var row = new Border { Child = content };
            if (!isHeading) row.Style = (Style)Application.Current.Resources[rowStyle];
            _laid.Add((row, applies));
            column.Children.Add(row);
        }
        Refresh();
        _ready = true;
        return column;
    }

    /// <summary>控件变了：该出现的行出现，再说一声。摆好之前是在填初值，不算。</summary>
    protected void Touch()
    {
        if (!_ready) return;
        Refresh();
        Edited?.Invoke();
    }

    private void Refresh()
    {
        foreach (var (row, applies) in _laid) row.Visibility = applies() ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <param name="applies">什么时候才显示。</param>
    protected void Add(string icon, string title, FrameworkElement control, string description, Func<bool>? applies = null) => Add(new SettingCard(icon, title, description, control).Compact(), applies);

    /// <summary>占满一整行的内容。</summary>
    protected void Add(FrameworkElement content, Func<bool>? applies = null) => _rows.Add((content, applies ?? (() => true), false));

    /// <summary>下面几行说的是什么。</summary>
    protected void Group(string title) => _rows.Add((new TextBlock { Text = title, Style = (Style)Application.Current.Resources["BodyStrongTextStyle"], Margin = new(16, 16, 16, 4) }, () => true, true));

    protected TextBox Line(string name, string text, string placeholder)
    {
        var box = new TextBox { Text = text, PlaceholderText = placeholder, Width = 260 };
        AutomationProperties.SetName(box, name);
        box.TextChanged += (_, _) => Touch();
        return box;
    }

    protected SecondsTimePicker Clock(string name, TimeSpan time)
    {
        var picker = new SecondsTimePicker(name) { Time = time };
        picker.Picked += Touch;
        return picker;
    }

    /// <summary>七个按钮，按下的那几天执行。</summary>
    protected (StackPanel View, Func<EquatableList<int>> Days) Week(EquatableList<int> days)
    {
        var view = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        var buttons = DayNames.Select((day, i) =>
        {
            var button = new ToggleButton { Content = day, IsChecked = days.Contains(i), Width = 36, Height = 36, Padding = new(0), CornerRadius = new(18) };
            AutomationProperties.SetName(button, $"星期{day}");
            button.Click += (_, _) => Touch();
            view.Children.Add(button);
            return button;
        }).ToArray();
        return (view, () => new(Enumerable.Range(0, 7).Where(i => buttons[i].IsChecked == true)));
    }

    protected ComboBox Choice(string name, IEnumerable<string> options, int selected, double width)
    {
        var box = new ComboBox { ItemsSource = options.ToList(), SelectedIndex = selected, Width = width };
        AutomationProperties.SetName(box, name);
        box.SelectionChanged += (_, _) => Touch();
        return box;
    }

    /// <summary>一个整数；清空了就放回原来的数。</summary>
    protected NumberBox Number(string name, int value, int least, int most)
    {
        var box = new NumberBox { Value = value, Minimum = least, Maximum = most, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline, Width = 140 };
        AutomationProperties.SetName(box, name);
        box.ValueChanged += (_, e) =>
        {
            if (double.IsNaN(e.NewValue)) box.Value = e.OldValue;
            else if (e.NewValue != Math.Round(e.NewValue)) box.Value = Math.Round(e.NewValue);
            else Touch();
        };
        return box;
    }

    protected static string NameOr(TextBox box) => box.Text.Trim() is { Length: > 0 } name ? name : ScheduledTask.Unnamed;
}
