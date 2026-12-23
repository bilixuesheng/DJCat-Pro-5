using DJCat.App.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace DJCat.App.Preferences;

/// <summary>
/// 设置页：一棵 Setting Section 树，一次看一级，进入和返回时推移。每一级第一次打开时才建，建好后留着，所以各自记得滚到了哪里。
/// </summary>
public sealed partial class SettingsPage : UserControl, IReleasable
{
    private readonly Bindings _bindings = new();
    private readonly Dictionary<SettingSection, ScrollViewer> _views = [];
    private SettingSection _current;

    internal SettingsPage(SettingSection root)
    {
        InitializeComponent();
        _current = root;
        Show(root);
    }

    internal void Open(SettingSection section)
    {
        if (section == _current) return;
        Show(section, Navigation.Slide(isForward: section.Route.Contains(_current)));
    }

    private void Show(SettingSection section, NavigationTransitionInfo? transition = null)
    {
        if (!_views.TryGetValue(section, out var view)) _views[section] = view = Build(section);
        _current = section;
        Crumbs.ItemsSource = section.Route.Select(s => s.Title).ToList();
        Stage.Show(view, transition);
        NotifyShown();
    }

    internal void NotifyShown() => _bindings.NotifyShown();

    private void OnCrumb(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args) => Open(_current.Route.ElementAt(args.Index));

    private ScrollViewer Build(SettingSection section)
    {
        var column = new StackPanel { Margin = new(12, 4, 16, 36), Spacing = 4 };
        foreach (var child in section.Children) column.Children.Add(SettingCard.Entry(child, () => Open(child)));
        foreach (var block in section.Blocks)
            column.Children.Add(block switch
            {
                SettingHeading heading => new TextBlock { Text = heading.Text, Margin = new(4, 16, 0, 4), Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] },
                SettingGroup { Items: [{ Details: not null } single] } => SettingCard.For(single, _bindings), // 展开卡自己带底板
                SettingGroup group => Plate(group),
                _ => throw new ArgumentOutOfRangeException(nameof(section)),
            });
        return new ScrollViewer { Content = column };
    }

    private Border Plate(SettingGroup group)
    {
        var stack = new StackPanel();
        foreach (var item in group.Items)
        {
            List<Border> rows = [new() { Child = SettingCard.For(item, _bindings) }];
            foreach (var option in item.Options?.Invoke(_bindings) ?? []) rows.Add(new() { Child = option, Padding = new(48, 4, 16, 4) }); // 与上面的标题对齐
            foreach (var row in rows)
            {
                if (stack.Children.Count > 0) row.Style = (Style)Application.Current.Resources["CardDividerStyle"];
                stack.Children.Add(row);
            }
            Refresh();
            item.Watch(_bindings, Refresh);

            void Refresh()
            {
                foreach (var row in rows) row.Visibility = item.IsShown ? Visibility.Visible : Visibility.Collapsed;
            }
        }
        return new Border { Style = (Style)Application.Current.Resources["CardPlateStyle"], Child = stack };
    }

    bool IReleasable.CanRelease => true; // 改了就已经存了
    public void Dispose() => _bindings.Dispose();
}
