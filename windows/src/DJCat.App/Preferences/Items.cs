using DJCat.App.Shell;
using DJCat.Core.Diagnostics;
using DJCat.Core.Settings;
using DJCat.Core.Theming;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;

namespace DJCat.App.Preferences;

/// <summary>各种 Setting Card。控件和设置双向跟着走：别处改了设置，卡片当场变。</summary>
internal static class Items
{
    public static SettingItem Toggle(string icon, string title, string description, Setting<bool> setting) => new(icon, title, description, bindings =>
    {
        var (view, set) = Switch(title, on => setting.Value = on);
        bindings.Follow(setting, set);
        return view;
    });

    /// <summary>开关，左边写着“开”或“关”。</summary>
    public static (FrameworkElement View, Action<bool> Set) Switch(string name, Action<bool> switched)
    {
        // 控件自带的“开/关”在开关右边，这里放到左边，右沿才和别的卡片对齐；12 是它给文字留的空。
        var state = new TextBlock { Text = "关", VerticalAlignment = VerticalAlignment.Center };
        var toggle = new ToggleSwitch { OnContent = "", OffContent = "", MinWidth = 0, Margin = new(0, 0, -12, 0) };
        AutomationProperties.SetName(toggle, name);
        toggle.Toggled += (_, _) =>
        {
            state.Text = toggle.IsOn ? "开" : "关";
            switched(toggle.IsOn);
        };
        return (new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { state, toggle } }, on => toggle.IsOn = on);
    }

    public static SettingItem Choice<T>(string icon, string title, string description, Setting<T> setting, params (T Value, string Text)[] options) => Choice(icon, title, description, setting, _ => { }, options);

    /// <param name="picked">在这张卡片上选了另一项之后。</param>
    public static SettingItem Choice<T>(string icon, string title, string description, Setting<T> setting, Action<T> picked, params (T Value, string Text)[] options) => new(icon, title, description, bindings =>
    {
        var box = new ComboBox { MinWidth = 140, ItemsSource = options.Select(o => o.Text).ToList() };
        AutomationProperties.SetName(box, title);
        bindings.Follow(setting, value => box.SelectedIndex = Array.FindIndex(options, o => EqualityComparer<T>.Default.Equals(o.Value, value)));
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex < 0 || options[box.SelectedIndex].Value is var value && EqualityComparer<T>.Default.Equals(value, setting.Value)) return;
            setting.Value = value;
            picked(value);
        };
        return box;
    });

    public static SettingItem Percent(string icon, string title, string description, Setting<int> setting) => new(icon, title, description, bindings =>
    {
        var number = new TextBlock { VerticalAlignment = VerticalAlignment.Center, MinWidth = 32, TextAlignment = TextAlignment.Right };
        var slider = new Slider { Width = 200, Minimum = 0, Maximum = 100, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(slider, title);
        bindings.Follow(setting, value => (slider.Value, number.Text) = (value, value.ToString()));
        slider.ValueChanged += (_, e) => setting.Value = (int)Math.Round(e.NewValue);
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { number, slider } };
    });

    public static SettingItem Text(string icon, string title, string description, Setting<string> setting, string placeholder) => new(icon, title, description, bindings =>
    {
        var box = new TextBox { Width = 240, PlaceholderText = placeholder };
        AutomationProperties.SetName(box, title);
        bindings.Follow(setting, value => { if (box.Text != value) box.Text = value; });
        box.TextChanged += (_, _) => setting.Value = box.Text;
        return box;
    });

    /// <summary>右边一个按钮；<paramref name="click"/> 拿到它，好在它的窗口里开对话框。</summary>
    public static SettingItem Button(string icon, string title, string description, string text, Action<Button> click) => new(icon, title, description, _ =>
    {
        var button = new Button { Content = text };
        button.Click += (_, _) => click(button);
        return button;
    });

    public static SettingItem Color(string icon, string title, string description, Setting<Argb> setting) => new(icon, title, description, bindings =>
    {
        var swatch = Swatch(setting.Value);
        var button = new Button { Padding = new(4), Content = swatch };
        AutomationProperties.SetName(button, title);
        bindings.Watch(setting, color => swatch.Background = Brush(color));
        button.Flyout = PickColor(() => setting.Value, color => setting.Value = color);
        return button;
    });

    /// <summary>选一张本地图片；选好以后 <paramref name="picked"/> 把来源切到“自定义”之类。</summary>
    public static SettingItem Image(string title, string description, Setting<string> path, Action picked) => Image(title, description, [".png", ".jpg", ".jpeg", ".bmp", ".webp"], file =>
    {
        path.Value = file;
        picked();
        return Task.CompletedTask;
    });

    public static SettingItem Image(string title, string description, string[] types, Func<string, Task> picked) => Button("FOLDER", title, description, "选择图片", async button =>
    {
        var file = await Pick(button, async window =>
        {
            var picker = new FileOpenPicker(window);
            foreach (var type in types) picker.FileTypeFilter.Add(type);
            return (await picker.PickSingleFileAsync())?.Path;
        });
        if (file is not null) await picked(file);
    });

    public static Task<string?> PickFolder(Button button) => Pick(button, async window => (await new FolderPicker(window).PickSingleFolderAsync())?.Path);

    /// <summary>打开系统的选择窗口；开着时按钮按不动，不会开第二个。</summary>
    public static async Task<T?> Pick<T>(Button button, Func<WindowId, Task<T?>> open) where T : class
    {
        button.IsEnabled = false;
        try { return await open(button.XamlRoot.ContentIslandEnvironment.AppWindowId); }
        catch (Exception e)
        {
            Log.Error("打不开选择文件的窗口", e);
            return null;
        }
        finally { button.IsEnabled = true; }
    }

    /// <summary>一小块颜色。</summary>
    public static Border Swatch(Argb color) => new() { Style = (Style)Application.Current.Resources["SwatchStyle"], Background = Brush(color) };

    public static SolidColorBrush Brush(Argb color) => new(color.ToColor());

    /// <summary>选颜色的浮层；点「确定」才算数，点外面等于取消。</summary>
    public static Flyout PickColor(Func<Argb> current, Action<Argb> picked)
    {
        var picker = new ColorPicker { IsAlphaEnabled = false, IsMoreButtonVisible = false, IsColorSpectrumVisible = true };
        var ok = new Button { Content = "确定", HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new(0, 12, 0, 0), Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var flyout = new Flyout { Content = new StackPanel { Children = { picker, ok } } };
        flyout.Opening += (_, _) => picker.Color = current().ToColor();
        ok.Click += (_, _) =>
        {
            flyout.Hide();
            var c = picker.Color;
            picked(new Argb(c.R, c.G, c.B));
        };
        return flyout;
    }
}
