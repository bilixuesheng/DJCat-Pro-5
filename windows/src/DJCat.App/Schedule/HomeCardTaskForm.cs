using DJCat.App.Home;
using DJCat.App.Preferences;
using DJCat.App.Shell;
using DJCat.Core.Home;
using DJCat.Core.Schedule;
using DJCat.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using Windows.System;

namespace DJCat.App.Schedule;

/// <summary>Home Card Task 的表单。换触发时机和任务类型时，各自填过的都留着。</summary>
internal sealed class HomeCardTaskForm : TaskForm<HomeCardTask>
{
    private readonly HomeCardTask _task; // 打开表单时的样子
    private readonly FormPlace _place;
    private readonly AutoTasks _auto;
    private readonly Notice _notice;
    private readonly TextBox _name;
    private readonly ComboBox _trigger, _event, _unit, _mode, _card = new() { Width = 280 }, _operation, _rotates;
    private readonly Func<string> _program, _arguments, _folder, _fixed;
    private readonly SecondsTimePicker _time, _startTime;
    private readonly Func<EquatableList<int>> _days;
    private readonly NumberBox _count;
    private readonly DatePicker _startDate;
    private readonly ActionList _actions;
    private readonly TextBlock _rotationText = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 220 };
    private List<HomeCard?> _targets = []; // 下拉框里的每一项；null 是已经不在的那张
    private string _targetKey, _targetTitle;
    private EquatableList<string> _rotation;

    public HomeCardTaskForm(HomeCardTask task, FormPlace place, AutoTasks auto, Notice notice)
    {
        (_task, _place, _auto, _notice, _targetKey, _targetTitle, _rotation) = (task, place, auto, notice, task.TargetKey, task.TargetTitle, task.Wallpaper.Rotation);
        Add("EDIT", "任务名称", _name = Line("任务名称", task.Name, "例如：打开课程表"), "设置该自动任务的标题");
        _name.MaxLength = HomeCardTask.LongestName;

        Group("什么时候");
        Add("HISTORY", "触发时机", _trigger = Choice("触发时机", HomeCardTask.TriggerNames, (int)task.Trigger, 180), "选择固定时间、软件行为、间隔时间或进程守护");
        Add("APPLICATION", "软件行为", _event = Choice("软件行为", HomeCardTask.EventNames, (int)task.Event, 220), "选择触发任务的软件行为", () => Trigger == TaskTrigger.Software);
        Add("ALBUM", "执行时间", _time = Clock("执行时间", task.Time), "设置触发任务的具体时间", () => Trigger == TaskTrigger.Time);
        (var week, _days) = Week(task.Weeks);
        Add("CALENDAR", "重复频率", week, EveryWeek, () => Trigger == TaskTrigger.Time);
        (_count, _unit) = (Number("间隔", task.Interval.Count, 1, Interval.Most), Choice("间隔的单位", Interval.UnitNames, (int)task.Interval.Unit, 90));
        Add("SYNC", "间隔", new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _count, _unit } }, "每隔多久执行一次", () => Trigger == TaskTrigger.Interval);
        _startDate = new() { Date = new DateTimeOffset(task.Interval.Start.Date), YearFormat = "{year.full}年", MonthFormat = "{month.integer}月", DayFormat = "{day.integer}日" };
        AutomationProperties.SetName(_startDate, "起始日期");
        _startDate.DateChanged += (_, _) => Touch();
        Add("CALENDAR", "起始日期", _startDate, "间隔从这一天开始算", () => Trigger == TaskTrigger.Interval);
        Add("ALBUM", "起始时间", _startTime = Clock("起始时间", task.Interval.Start.TimeOfDay), "没开时错过的，下次打开补一次", () => Trigger == TaskTrigger.Interval);

        Group("做什么");
        (var program, _program) = Settled("守护程序", task.Program.Path, "要一直开着的 .exe", PickFile(".exe"), path => Program(path).Problem(Others, HomeTaskRunner.Exists));
        Add("APPLICATION", "守护程序", program, "电教猫运行期间，它一不在就把它重新打开", () => Trigger == TaskTrigger.Guard);
        (var arguments, _arguments) = Settled("启动参数", task.Program.Arguments, "可选，例如 --tray");
        Add("COMMAND_PROMPT", "启动参数", arguments, "重新打开时传给程序的参数", () => Trigger == TaskTrigger.Guard);
        (var folder, _folder) = Settled("工作目录", task.Program.Folder, "默认为程序所在的文件夹", Items.PickFolder);
        Add("FOLDER", "工作目录", folder, "重新打开程序时使用的工作目录", () => Trigger == TaskTrigger.Guard);
        Add("APPLICATION", "任务类型", _mode = Choice("任务类型", HomeCardTask.ModeNames, (int)task.Mode, 180), "执行已有主页卡片、编排自定义动作，或更换桌面壁纸", () => Trigger != TaskTrigger.Guard);
        Add("HOME", "已有卡片", Cards(), "触发后执行所选主页卡片", () => Does(TaskMode.Card));
        Add("POWER_BUTTON", "执行动作", _operation = Choice("执行动作", new[] { "打开", "关闭" }, task.Closes ? 1 : 0, 180), "选择打开或关闭所选默认功能", () => Does(TaskMode.Card) && CanClose);
        _actions = new ActionList(place.Open, task.Actions) { Margin = new(16, 12, 16, 12) };
        _actions.Changed += Touch;
        Add(_actions, () => Does(TaskMode.Actions));
        Add("PHOTO", "壁纸", _rotates = Choice("壁纸", new[] { "固定", "轮换" }, task.Wallpaper.Rotates ? 1 : 0, 180), "每次都设回同一张，或按列表轮换；所有屏幕同一张", () => Does(TaskMode.Wallpaper));
        (var picture, _fixed) = Settled("固定壁纸", task.Wallpaper.Fixed, "JPG、PNG 或 BMP 图片", PickFile([.. HomeAction.WallpaperTypes]), path => WallpaperPlan.ProblemWith(path, HomeTaskRunner.Exists));
        Add("PHOTO", "固定壁纸", picture, "每次执行都换成这一张", () => Does(TaskMode.Wallpaper) && !Rotates);
        Add("ALBUM", "轮换列表", Rotation(), "每次换下一张，最后一张之后回到第一张", () => Does(TaskMode.Wallpaper) && Rotates);
    }

    public override HomeCardTask Value => _task with
    {
        Name = NameOr(_name), Trigger = Trigger, Event = (SoftwareEvent)_event.SelectedIndex, Time = _time.Time, Weeks = _days(), Program = Program(_program()),
        Interval = new((int)_count.Value, (IntervalUnit)_unit.SelectedIndex, _startDate.Date.Date + _startTime.Time),
        Mode = (TaskMode)_mode.SelectedIndex, TargetKey = _targetKey, TargetTitle = _targetTitle, Closes = CanClose && _operation.SelectedIndex == 1,
        Actions = new(_actions.Actions), Wallpaper = new(Rotates, _fixed(), _rotation),
    };

    public override string? Problem => Value is var value && value.Trigger == TaskTrigger.Guard ? value.Program.Problem(Others, HomeTaskRunner.Exists) : value.Mode switch
    {
        TaskMode.Actions => _actions.Problem(),
        TaskMode.Wallpaper => value.Wallpaper.Problem(HomeTaskRunner.Exists),
        _ => _targets.Exists(c => c?.Key == _targetKey) ? null : "请选择一个当前存在的主页卡片",
    };

    private TaskTrigger Trigger => (TaskTrigger)_trigger.SelectedIndex;
    private bool Rotates => _rotates.SelectedIndex == 1;
    private bool CanClose => HomeBoard.Defaults.Any(c => c.Key == _targetKey); // 只有 Default Home Card 关得掉
    private IEnumerable<HomeCardTask> Others => _auto.Tasks.All.Where(t => t.Id != _task.Id);

    private bool Does(TaskMode mode) => Trigger != TaskTrigger.Guard && _mode.SelectedIndex == (int)mode;

    private GuardedProgram Program(string path) => new(path, _arguments(), _folder());

    public override void Renew()
    {
        FillCards();
        ShowRotation();
    }

    /// <summary>
    /// 输完才算数的一行：离开输入框、按回车或者选好了文件时才存。边打边存的话，打到一半的路径会被当成新规则去打开。
    /// </summary>
    /// <param name="pick">「选择」按钮打开什么；没有就不要按钮。</param>
    /// <param name="problem">为什么不能存；存不了就放回原来的。</param>
    private (FrameworkElement View, Func<string> Text) Settled(string name, string text, string placeholder, Func<Button, Task<string?>>? pick = null, Func<string, string?>? problem = null)
    {
        var box = new TextBox { Text = text, PlaceholderText = placeholder, Width = pick is null ? 260 : 200 };
        AutomationProperties.SetName(box, name);
        box.LostFocus += (_, _) => Settle();
        box.KeyDown += (_, e) => { if (e.Key == VirtualKey.Enter) Settle(); };
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { box } };
        if (pick is not null)
        {
            var button = new Button { Content = "选择" };
            AutomationProperties.SetName(button, $"选择{name}");
            button.Click += async (_, _) =>
            {
                if (await pick(button) is not { } picked) return;
                box.Text = picked;
                Settle();
            };
            line.Children.Add(button);
        }
        return (line, () => _place.IsNew ? Typed() : text);

        string Typed() => pick is null ? box.Text.Trim() : box.Text.Trim().Trim('"'); // “复制文件地址”带着引号

        void Settle()
        {
            var typed = Typed();
            if (_place.IsNew || typed == text) return;
            if (problem?.Invoke(typed) is { } why)
            {
                box.Text = text;
                _notice(InfoBarSeverity.Error, "无法保存", why, 3);
                return;
            }
            text = typed;
            Touch();
        }
    }

    private static Func<Button, Task<string?>> PickFile(params string[] types) => button => Items.Pick(button, async window =>
    {
        var picker = new FileOpenPicker(window);
        foreach (var type in types) picker.FileTypeFilter.Add(type);
        return (await picker.PickSingleFileAsync())?.Path;
    });

    private ComboBox Cards()
    {
        AutomationProperties.SetName(_card, "已有卡片");
        _card.PlaceholderText = "暂无可用主页卡片";
        FillCards();
        _card.SelectionChanged += (_, _) =>
        {
            if (_card.SelectedIndex < 0 || _targets[_card.SelectedIndex] is not { } card || card.Key == _targetKey) return; // 换列表的途中有一刻什么都没选
            (_targetKey, _targetTitle) = (card.Key, card.Title);
            Touch();
        };
        return _card;
    }

    private void FillCards()
    {
        var targets = HomeCardTask.Targets(App.Services.Board.Cards);
        if (_targetKey.Length == 0 && _place.IsNew && targets is [var first, ..]) (_targetKey, _targetTitle) = (first.Card.Key, first.Card.Title);
        var at = targets.FindIndex(t => t.Card.Key == _targetKey);
        var labels = targets.Select(t => t.Label).ToList();
        List<HomeCard?> cards = [.. targets.Select(t => t.Card)];
        if (at >= 0) _targetTitle = cards[at]!.Title;
        else if (_targetKey.Length > 0)
        {
            cards.Insert(0, null);
            labels.Insert(0, $"{(_targetTitle.Length > 0 ? _targetTitle : _targetKey)}（已失效）");
            at = 0;
        }
        if (_card.ItemsSource is List<string> shown && shown.SequenceEqual(labels) && _targets.SequenceEqual(cards)) return;
        _targets = cards;
        _card.ItemsSource = labels;
        _card.SelectedIndex = at;
    }

    private StackPanel Rotation()
    {
        ShowRotation();
        var edit = new Button { Content = "编辑" };
        AutomationProperties.SetName(edit, "编辑轮换列表");
        edit.Click += (_, _) => _place.Open(new RotationEditor(_rotation, _auto.States[_task.Id].Wallpaper, paths =>
        {
            var state = _auto.States[_task.Id];
            if (new WallpaperPlan(true, "", _rotation).SuccessorIn(paths, state.Wallpaper) is { } next) _auto.States[_task.Id] = state with { WallpaperNext = next };
            _rotation = new(paths);
            ShowRotation();
            Touch();
        }).Page);
        return new() { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _rotationText, edit } };
    }

    private void ShowRotation() => _rotationText.Text = new WallpaperPlan(true, "", _rotation).DescribeRotation(_auto.States[_task.Id].Wallpaper);
}
