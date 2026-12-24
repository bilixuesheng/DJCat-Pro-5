using DJCat.App.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace DJCat.App.Preferences;

/// <summary>
/// 设置页：一棵 Setting Section 树，一次看一级，进入和返回时推移。每一级打开时新建、离开时放掉，只记得各自滚到了哪里。
/// </summary>
public sealed partial class SettingsPage : Page, IReleasable
{
    private readonly Dictionary<SettingSection, double> _offsets = [];
    private Bindings _bindings = new(); // 眼下这一级的
    private SettingSection _current;
    private ScrollViewer _view;

    public SettingsPage()
    {
        InitializeComponent();
        _current = SettingTree.Build(App.Services, (severity, title, message, seconds) => Noticed?.Invoke(severity, title, message, seconds));
        _view = Show();
    }

    /// <summary>要弹一条提示。</summary>
    internal event Notice? Noticed;

    internal void Open(SettingSection section)
    {
        if (section == _current) return;
        var transition = Navigation.Slide(isForward: section.Route.Contains(_current));
        _offsets[_current] = _view.VerticalOffset;
        _bindings.Dispose();
        (_bindings, _current) = (new(), section);
        _view = Show(transition);
    }

    private ScrollViewer Show(NavigationTransitionInfo? transition = null)
    {
        var view = Build(_current);
        if (_offsets.TryGetValue(_current, out var offset)) view.Loaded += Restore;
        Crumbs.ItemsSource = _current.Route.Select(s => s.Title).ToList();
        Stage.Show(view, transition);
        NotifyShown();
        return view;

        void Restore(object sender, RoutedEventArgs e)
        {
            view.Loaded -= Restore; // 从别的页面切回来也会再来一次，那时位置还在
            view.UpdateLayout(); // 排过一遍才知道有多长，才滚得过去
            view.ChangeView(null, offset, null, disableAnimation: true);
        }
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
                SettingOwn own => own.Content(_bindings),
                _ => throw new ArgumentOutOfRangeException(nameof(section)),
            });
        return new ScrollViewer { Content = column };
    }

    private Border Plate(SettingGroup group)
    {
        var stack = new StackPanel();
        foreach (var item in group.Items)
        {
            List<Border> rows = [item.Whole is { } whole ? Below(whole(_bindings), 12) : new() { Child = SettingCard.For(item, _bindings) }];
            foreach (var option in item.Options?.Invoke(_bindings) ?? []) rows.Add(Below(option, 4));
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

        static Border Below(FrameworkElement content, double space) => new() { Child = content, Padding = new(48, space, 16, space) }; // 与上面的标题对齐
    }

    bool IReleasable.CanRelease => true; // 改了就已经存了
    public void Dispose() => _bindings.Dispose();
}
