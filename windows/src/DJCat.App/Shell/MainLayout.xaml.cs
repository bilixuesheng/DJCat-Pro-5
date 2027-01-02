using DJCat.App.Home;
using DJCat.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace DJCat.App.Shell;

/// <summary>主窗口的样子：标题栏、侧边栏和右边放页面的一块，跟着设置走。设置里的预览也用它。</summary>
public sealed partial class MainLayout : UserControl
{
    internal const string Home = "主页", Store = "应用下载", Credits = "特别鸣谢", Settings = "设置";
    private readonly Dictionary<string, RadioButton> _rail = [];
    private readonly Dictionary<string, InfoBadge> _dots = [];

    public MainLayout()
    {
        InitializeComponent();
        // XAML 认不出 GoBack 这个键名（键盘上的「后退」键），两个都写在这里。
        BackButton.KeyboardAccelerators.Add(new() { Key = VirtualKey.Left, Modifiers = VirtualKeyModifiers.Menu });
        BackButton.KeyboardAccelerators.Add(new() { Key = VirtualKey.GoBack });
        var group = Guid.NewGuid().ToString(); // 同名的一组在整个窗口里只能选中一个，预览里的不能和真的算一组
        Add(TopRail, Home, "HOME");
        Add(TopRail, Store, "APPLICATION");
        Add(BottomRail, Credits, "HEART");
        Add(BottomRail, Settings, "SETTING");

        void Add(StackPanel rail, string name, string icon)
        {
            var dot = _dots[name] = new InfoBadge { Width = 8, Height = 8, Margin = new(0, -2, -6, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
            var item = _rail[name] = new RadioButton
            {
                Style = (Style)Application.Current.Resources["RailItemStyle"], GroupName = group,
                Content = new StackPanel { Spacing = 4, Children = { new Grid { HorizontalAlignment = HorizontalAlignment.Center, Children = { CardFace.Glyph(icon, 20), dot } }, new TextBlock { Text = name, HorizontalAlignment = HorizontalAlignment.Center } } },
            };
            AutomationProperties.SetName(item, name);
            item.Checked += (_, _) => Picked?.Invoke(name);
            rail.Children.Add(item);
        }
    }

    /// <summary>侧边栏换了一项。</summary>
    internal event Action<string>? Picked;

    internal FrameworkElement TitleArea => TitleRow;

    /// <summary>标题栏最左边的返回按钮，在比侧边栏低一级的页面上才露出来。</summary>
    internal Button Back => BackButton;

    /// <summary>右边放的页面。</summary>
    internal UIElement? Page { set => Panel.Child = value; }

    /// <summary>侧边栏选中的那一项；停在别处的页面上是 null。</summary>
    internal string? Selected
    {
        get => _rail.FirstOrDefault(item => item.Value.IsChecked == true).Key;
        set
        {
            foreach (var (name, item) in _rail) item.IsChecked = name == value;
        }
    }

    /// <summary>图标右上角的点：里面有更新。</summary>
    internal void Mark(string name, bool hasUpdate)
    {
        _dots[name].Visibility = hasUpdate ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetItemStatus(_rail[name], hasUpdate ? "有更新" : "");
    }

    internal string Title => TitleText.Text;

    internal double TitleWidth { set => TitleText.MaxWidth = value; }

    internal bool IsSeeThrough { set => Backplate.Visibility = value ? Visibility.Collapsed : Visibility.Visible; }

    /// <summary>标题栏里的图标，图片文件。</summary>
    internal string Logo { set => LogoImage.Source = ImageFile.Load(value, 18); }

    internal void Follow(PersonalizationSettings settings, Bindings bindings)
    {
        bindings.Follow(settings.WindowTitle, text => TitleText.Text = text.Trim() is { Length: > 0 } custom ? custom : Program.Title);
        bindings.Follow(settings.ShowCreditsPage, on => _rail[Credits].Visibility = on ? Visibility.Visible : Visibility.Collapsed);
    }
}
