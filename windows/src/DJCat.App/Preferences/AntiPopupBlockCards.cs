using DJCat.App.Shell;
using DJCat.Core.Compatibility;
using DJCat.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Preferences;

/// <summary>设置 › 反弹窗拦截，和根页最上面建议开启它的提示。开关和换名都要重启，所以先问，答应了才改设置。</summary>
internal static class AntiPopupBlockCards
{
    private const string Title = AntiPopupBlock.Title;

    public static SettingSection AddTo(SettingSection root, AntiPopupBlock block, Notice notify)
    {
        var s = block.Settings;
        void Tell(string problem) => notify(InfoBarSeverity.Error, Title, problem);
        SettingItem When(DisguiseMode mode, SettingItem item) => item.When(s.AntiPopupBlock, on => on).When(s.AntiPopupBlockMode, m => m == mode);
        return root.Add(new(Title, "HIDE", "被弹窗拦截软件误关窗口时的兼容开关")).Linked(
            Enabled(block, Tell),
            Mode(s).When(s.AntiPopupBlock, on => on),
            When(DisguiseMode.Auto, Interval(s) with { Describe = Describe(block, name => $"每隔这么多天自动换一个随机伪装名（当前：{name}）") }),
            When(DisguiseMode.Manual, Items.Button("SYNC", "换一个伪装名称", "", "换一个", async button =>
            {
                var name = block.Suggest();
                if (await Ask(button, $"把伪装名称换成「{name}」并重启电教猫生效？") && block.Rename(name) is { } problem) Tell(problem);
            }) with { Describe = Describe(block, name => $"随机换成另一个英文名，下次重启生效（当前：{name}）") }),
            When(DisguiseMode.Manual, Items.Button("EDIT", "自定义伪装名称", "手动填一个英文软件名，下次重启生效", "自定义", async button =>
            {
                if (await AskName(button, block) is { } name && name != block.Name && block.Rename(name) is { } problem) Tell(problem);
            })));
    }

    private static SettingItem Enabled(AntiPopupBlock block, Action<string> tell) => new("HIDE", Title, $"有些弹窗拦截软件（如希沃管家）会把电教猫的窗口误当成广告弹窗关掉。开启后，电教猫在 Windows 里显示的产品名称会换成一个普通英文名，这类软件就不再误认、也不再关它的窗口——只改电教猫自己在文件属性里的名字，不动任何其它软件，界面里显示的仍是「{Program.Name}」。开启或关闭都需要重启电教猫才生效。", bindings =>
    {
        var setting = block.Settings.AntiPopupBlock;
        FrameworkElement view = null!;
        Action<bool> set = null!;
        (view, set) = Items.Switch(Title, async on =>
        {
            if (on == setting.Value) return;
            if (await Ask(view, $"{(on ? "开启" : "关闭")}反弹窗拦截需要重启电教猫才能生效，现在重启？"))
            {
                if (block.Turn(on) is not { } problem) return; // 正在退出，别再碰界面
                tell(problem);
            }
            set(setting.Value);
        });
        bindings.Follow(setting, set);
        return view;
    });

    /// <summary>两种模式左右排开，点一下就切过去，下面的卡片跟着换；和 Pro 5 一样不用展开菜单（作者 2027-01-02 要的）。</summary>
    private static SettingItem Mode(CompatibilitySettings s) => new("SETTING", "管理模式", "自动管理每隔几天自动换名，手动管理只在你手动换时才换", bindings =>
    {
        SelectorBarItem auto = new() { Text = "自动管理" }, manual = new() { Text = "手动管理" };
        var bar = new SelectorBar { Items = { auto, manual }, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(bar, "管理模式");
        bindings.Follow(s.AntiPopupBlockMode, mode => bar.SelectedItem = mode == DisguiseMode.Manual ? manual : auto);
        bar.SelectionChanged += (_, _) => s.AntiPopupBlockMode.Value = bar.SelectedItem == manual ? DisguiseMode.Manual : DisguiseMode.Auto;
        return bar;
    });

    private static SettingItem Interval(CompatibilitySettings s) => new("SYNC", "轮换间隔", "", bindings =>
    {
        var box = new NumberBox { Width = 140, Minimum = 1, Maximum = 30, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline };
        AutomationProperties.SetName(box, "轮换间隔");
        bindings.Follow(s.AntiPopupBlockRotateDays, days => box.Value = days);
        box.ValueChanged += (_, e) =>
        {
            if (!double.IsNaN(e.NewValue)) s.AntiPopupBlockRotateDays.Value = (int)Math.Round(e.NewValue);
            box.Value = s.AntiPopupBlockRotateDays.Value; // 清空了放回原来的数，小数取整
        };
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { box, new TextBlock { Text = "天", VerticalAlignment = VerticalAlignment.Center } } };
    });

    private static Action<Bindings, Action<string>> Describe(AntiPopupBlock block, Func<string, string> text) => (bindings, write) => bindings.Follow(block.Settings.DisguisedProductName, _ => write(text(block.Name)));

    private static Task<bool> Ask(FrameworkElement owner, string text) => Dialogs.Ask(owner, Title, text, "立即重启");

    /// <summary>让人填一个名字；点「确定并重启」就是答应了，不再问一遍。取消是 null。</summary>
    private static async Task<string?> AskName(FrameworkElement owner, AntiPopupBlock block)
    {
        var box = new TextBox { Text = block.Name, PlaceholderText = "填一个像正常软件的英文名，如 SmartClass 4" };
        var wrong = new TextBlock { Text = $"名称不能为空，也不能就是「{block.HonestName}」", TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Style = (Style)Application.Current.Resources["CriticalCaptionStyle"] };
        AutomationProperties.SetName(box, "自定义伪装名称");
        box.TextChanged += (_, _) => wrong.Visibility = Visibility.Collapsed;
        var dialog = new AppDialog(owner) { Title = "自定义伪装名称", Content = new StackPanel { Width = 360, Spacing = 8, Children = { box, wrong } }, PrimaryButtonText = "确定并重启", CloseButtonText = "取消", DefaultButton = ContentDialogButton.Primary };
        dialog.PrimaryButtonClick += (_, e) =>
        {
            e.Cancel = block.Accept(box.Text) is null;
            if (e.Cancel) wrong.Visibility = Visibility.Visible;
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? block.Accept(box.Text) : null;
    }

    /// <summary>反拦截提示：不检查窗口是不是真被关过，没开就一直建议。</summary>
    /// <param name="point">指给人看那一行，不替他进去。</param>
    public static FrameworkElement Tip(AntiPopupBlock block, Action point)
    {
        var (go, never) = (new Button { Content = "前往开启反弹窗拦截", Style = (Style)Application.Current.Resources["AccentButtonStyle"] }, new Button { Content = "不再显示" });
        var bar = new InfoBar
        {
            Severity = InfoBarSeverity.Warning, IsOpen = true, Margin = new(0, 0, 0, 6), Visibility = block.ShowsTip ? Visibility.Visible : Visibility.Collapsed,
            Message = $"若「{Program.Name}」主页以外的窗口（投送、设置、各种对话框等）刚打开几秒就自动消失，可能是被希沃管家等弹窗拦截软件误当成广告弹窗关掉了。可以试试开启「反弹窗拦截」。",
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new(0, 4, 0, 12), Children = { go, never } },
        };
        go.Click += (_, _) => point();
        never.Click += (_, _) => Leave(block.DismissTip);
        bar.CloseButtonClick += (_, _) => Leave(block.HideTip);
        bar.Loaded += (_, _) =>
        {
            if (Visuals.Find<Button>(bar, "CloseButton") is { } close) ToolTipService.SetToolTip(close, "本次隐藏（下次启动仍会显示）"); // 它自带的提示只写着“关闭”；藏着的还没有这个按钮
        };
        return bar;

        void Leave(Action how)
        {
            how();
            bar.Visibility = Visibility.Collapsed;
        }
    }
}
