using DJCat.App.Home;
using DJCat.App.Preferences;
using DJCat.App.Shell;
using DJCat.Core.Home;
using DJCat.Core.Schedule;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Schedule;

/// <summary>一类 Scheduled Task 的页面里各不相同的部分。</summary>
/// <param name="NewTitle">新建对话框的标题。</param>
/// <param name="Empty">一条都没有时的话。</param>
/// <param name="Fresh">新任务一开始是什么样。</param>
/// <param name="Buttons">已有任务左下角的按钮；拿到的函数返回任务现在的样子。</param>
internal sealed record TaskKind<T>(string Title, string Icon, string NewTitle, string Empty, TaskList<T> Tasks, Func<T> Fresh, Func<T, FormPlace, TaskForm<T>> Form, Func<Func<T>, IEnumerable<Button>> Buttons) where T : ScheduledTask
{
    /// <summary>卡片上名字下面的那句话。</summary>
    public Func<T, string> Describe { get; init; } = task => task.Summary;

    /// <summary>外面的东西变了以后，这条任务该变成什么样。</summary>
    public Func<T, T> Renew { get; init; } = task => task;
}

/// <summary>表单摆在哪。</summary>
/// <param name="IsNew">在新建对话框里，点了「添加」才算数；不然改了当场存。</param>
/// <param name="Open">在对话框里再打开一页。</param>
internal sealed record FormPlace(bool IsNew, Action<DialogPage> Open);

/// <summary>一类 Scheduled Task 的列表：总开关、新建和一张张展开就能改的卡片，改了当场存。三类任务共用。</summary>
public sealed partial class TaskBoard : UserControl
{
    private readonly Dictionary<UIElement, Action> _renewals = [];

    public TaskBoard()
    {
        InitializeComponent();
        (BackIcon.Glyph, AddIcon.Glyph) = (IconLibrary.Glyph("RETURN"), IconLibrary.Glyph("ADD"));
        BackButton.Click += (_, _) => Left?.Invoke();
    }

    /// <summary>点了「返回」。</summary>
    internal event Action? Left;

    /// <summary>任务用到的东西在外面变了，卡片跟着变。</summary>
    internal void Renew()
    {
        foreach (var renew in _renewals.Values.ToList()) renew();
    }

    /// <summary>只叫一次。</summary>
    internal void Show<T>(TaskKind<T> kind, Bindings bindings) where T : ScheduledTask
    {
        (TitleText.Text, EmptyText.Text) = (kind.Title, kind.Empty);
        AutomationProperties.SetName(AddButton, kind.NewTitle);
        ToolTipService.SetToolTip(AddButton, kind.NewTitle);
        foreach (var task in kind.Tasks.All) Cards.Children.Add(Card(task));
        ShowEmpty();
        bindings.Follow(kind.Tasks.Enabled, on =>
        {
            Master.IsOn = AddButton.IsEnabled = on;
            foreach (var card in Cards.Children.Cast<Control>()) card.IsEnabled = on;
        });
        Master.Toggled += (_, _) => kind.Tasks.Enabled.Value = Master.IsOn;
        AddButton.Click += async (_, _) =>
        {
            TaskForm<T> form = null!;
            if (!await PagedDialog.Show(this, dialog =>
            {
                form = kind.Form(kind.Fresh(), new(true, dialog.Push));
                var view = new ScrollViewer { Content = form.Lay("CardPlateStyle", 4), Padding = new(0, 0, 16, 0), Margin = new(0, 0, -16, 0) };
                return new(kind.NewTitle, view, "添加", () => Task.FromResult(form.Problem));
            })) return;
            var task = form.Value;
            kind.Tasks.Add(task);
            Cards.Children.Insert(0, Card(task));
            ShowEmpty();
        };

        Expander Card(T task)
        {
            var toggle = new ToggleSwitch { IsOn = task.Enabled, OnContent = "", OffContent = "", MinWidth = 0, Margin = new(0, 0, -12, 0) };
            var header = new SettingCard(kind.Icon, task.Name, "", toggle) { Margin = new(-16, 0, 0, 0) }; // 表头自带 16 的左边距，抵掉才和表单对齐
            var card = new Expander { Header = header, Padding = new(0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            TaskForm<T>? form = null;
            Label();
            _renewals[card] = () =>
            {
                form?.Renew();
                Save(kind.Renew(task));
                Label();
            };
            toggle.Toggled += (_, _) => Save((T)(task with { Enabled = toggle.IsOn }));
            card.Expanding += (_, _) => card.Content ??= Details(); // 表单第一次展开才建
            return card;

            StackPanel Details()
            {
                form = kind.Form(task, new(false, async page => await PagedDialog.Show(this, _ => page)));
                form.Edited += () => Save((T)(form.Value with { Enabled = task.Enabled }));
                var delete = CardFace.Button("DELETE", "删除任务");
                delete.HorizontalAlignment = HorizontalAlignment.Right;
                delete.Click += (_, _) =>
                {
                    var index = Cards.Children.IndexOf(card);
                    kind.Tasks.Remove(index);
                    Cards.Children.RemoveAt(index);
                    _renewals.Remove(card);
                    ShowEmpty();
                };
                var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                foreach (var button in kind.Buttons(() => task)) left.Children.Add(button);
                var details = form.Lay("CardDividerStyle", 0);
                details.Children.Add(new Border { Style = (Style)Application.Current.Resources["CardDividerStyle"], Padding = new(16, 12, 16, 12), Child = new Grid { Children = { left, delete } } });
                return details;
            }

            void Save(T changed)
            {
                if (changed == task) return;
                task = changed;
                kind.Tasks.Replace(Cards.Children.IndexOf(card), task);
                Label();
            }

            void Label()
            {
                header.Label(task.Name, kind.Describe(task));
                AutomationProperties.SetName(card, task.Name);
                AutomationProperties.SetName(toggle, $"启用“{task.Name}”");
            }
        }

        void ShowEmpty() => EmptyText.Visibility = Cards.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
