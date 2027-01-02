using DJCat.App.Shell;
using DJCat.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace DJCat.App.Preferences;

/// <summary>
/// 设置页：一棵 Setting Section 树，一次看一级，进入和返回时推移。每一级打开时新建、离开时放掉，只记得各自滚到了哪里。
/// </summary>
public sealed partial class SettingsPage : Page, IReleasable, ILeveled
{
    private readonly Dictionary<SettingSection, double> _offsets = [];
    private Bindings _bindings = new(); // 眼下这一级的
    private readonly SettingIndex<Place> _index;
    private readonly Dictionary<object, FrameworkElement> _cards = new(ReferenceEqualityComparer.Instance); // 眼下这一级的每张卡片和通往下一级的每一行，键是它的描述
    private readonly Border _outline = new() { Style = (Style)Application.Current.Resources["OutlineStyle"], OpacityTransition = new() { Duration = TimeSpan.FromMilliseconds(200) } };
    private readonly Ticker _fade;
    private IReadOnlyList<(string Text, Place Place)> _found = [];
    private Canvas _over = new();
    private SettingSection _current;
    private ScrollViewer _view;

    private sealed record Place(SettingSection Section, SettingItem Item);

    public SettingsPage()
    {
        InitializeComponent();
        _current = SettingTree.Build(App.Services, (severity, title, message, seconds) => Noticed?.Invoke(severity, title, message, seconds), Point);
        _index = new(_current.WithDescendants.SelectMany(section => section.Blocks.OfType<SettingGroup>().SelectMany(group => group.Items).Where(item => item.Title.Length > 0)
            .Select(item => new IndexedSetting<Place>(item.Title, string.Join(" › ", section.Route.Skip(1).Select(s => s.Title)), new(section, item), () => item.IsShown))).ToList());
        _fade = new(() => _outline.Opacity = 0);
        _view = Show();
    }

    /// <summary>要弹一条提示。</summary>
    internal event Notice? Noticed;

    /// <summary>给搜索框的建议。</summary>
    internal IReadOnlyList<string>? Suggest(string keyword)
    {
        _found = _index.Find(keyword);
        return keyword.Trim().Length == 0 ? null : _found.Count == 0 ? new[] { "无匹配项" } : _found.Select(f => f.Text).ToList();
    }

    /// <summary>去一条建议指的那张卡片，滚到看得见的地方，描一圈边。不替人改设置，也不动别的卡片。</summary>
    /// <param name="suggestion">没有就是第一条。</param>
    internal bool Reveal(string? suggestion)
    {
        var place = suggestion is null ? _found.FirstOrDefault().Place : _found.FirstOrDefault(f => f.Text == suggestion).Place;
        if (place is null) return false;
        _found = [];
        var opened = place.Section != _current;
        _offsets.Remove(place.Section); // 要去的是那张卡片，不是上次停的地方
        Open(place.Section);
        var (view, card) = (_view, _cards[place.Item]);
        if (view.IsLoaded) Outline(view, card, !opened);
        else view.Loaded += OnLoaded;
        return true;

        void OnLoaded(object sender, RoutedEventArgs e)
        {
            view.Loaded -= OnLoaded;
            Outline(view, card, !opened);
        }
    }

    /// <summary>指给人看眼下这一级里通往 <paramref name="section"/> 的那一行。</summary>
    private void Point(SettingSection section) => Outline(_view, _cards[section], animate: true);

    /// <summary>滚到一张卡片或者一行看得见的地方，描一圈边。</summary>
    private void Outline(ScrollViewer view, FrameworkElement card, bool animate)
    {
        view.UpdateLayout();
        card.StartBringIntoView(new() { AnimationDesired = animate, TargetRect = new(0, -24, card.ActualWidth, card.ActualHeight + 48) });
        var at = card.TransformToVisual((UIElement)view.Content).TransformPoint(default);
        (_outline.Width, _outline.Height) = (card.ActualWidth, card.ActualHeight);
        Canvas.SetLeft(_outline, at.X);
        Canvas.SetTop(_outline, at.Y);
        _outline.Opacity = 1;
        _fade.Start(TimeSpan.FromMilliseconds(1700));
    }

    /// <summary>更新卡片正开着：进展写在上面，不用另外提示。</summary>
    internal bool ShowsUpdate => _current.Title == SettingTree.About;

    internal void OpenUpdate() => Open(_current.Route.First().Children.Single(s => s.Title == SettingTree.About));

    internal void Open(SettingSection section)
    {
        if (section == _current) return;
        var transition = Navigation.Slide(isForward: section.Route.Contains(_current));
        _offsets[_current] = _view.VerticalOffset;
        _bindings.Dispose();
        (_bindings, _current) = (new(), section);
        _view = Show(transition);
        LevelChanged?.Invoke();
    }

    bool ILeveled.IsInside => _current.Parent is not null;
    public event Action? LevelChanged;
    void ILeveled.GoUp() => Open(_current.Parent!);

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
        _cards.Clear();
        var column = new StackPanel { Margin = new(12, 4, 16, 36), Spacing = 4 };
        foreach (var block in section.Blocks)
            column.Children.Add(block switch
            {
                SettingEntry { Section: var child } => _cards[child] = SettingCard.Entry(child, () => Open(child)),
                SettingHeading heading => new TextBlock { Text = heading.Text, Margin = new(4, 16, 0, 4), Style = (Style)Application.Current.Resources["BodyStrongTextStyle"] },
                SettingGroup { Items: [{ Details: not null } single] } => _cards[single] = SettingCard.For(single, _bindings), // 展开卡自己带底板
                SettingGroup group => Plate(group),
                SettingOwn own => own.Content(_bindings),
                _ => throw new ArgumentOutOfRangeException(nameof(section)),
            });
        _over.Children.Clear(); // 不能问 _outline.Parent：页面还没显示出来时它是空的
        _over = new() { Children = { _outline } };
        return new ScrollViewer { Content = new Grid { Children = { column, _over } } };
    }

    private Border Plate(SettingGroup group)
    {
        var stack = new StackPanel();
        foreach (var item in group.Items)
        {
            List<Border> rows = [item switch
            {
                { Whole: { } drawn, Title.Length: > 0 } => new() { Child = drawn(_bindings) },
                { Whole: { } row } => Below(row(_bindings), 12),
                _ => new() { Child = SettingCard.For(item, _bindings) },
            }];
            _cards[item] = rows[0];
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
        var plate = new Border { Style = (Style)Application.Current.Resources["CardPlateStyle"], Child = stack };
        if (group.Items is [var alone]) _cards[alone] = plate;
        return plate;

        static Border Below(FrameworkElement content, double space) => new() { Child = content, Padding = new(48, space, 16, space) }; // 与上面的标题对齐
    }

    bool IReleasable.CanRelease => true; // 改了就已经存了

    public void Dispose()
    {
        _fade.Stop();
        _bindings.Dispose();
    }
}
