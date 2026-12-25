using DJCat.App.Shell;
using DJCat.Core.Settings;
using Microsoft.UI.Xaml;

namespace DJCat.App.Preferences;

/// <summary>设置页的一个 Setting Section：卡片、小标题和下一级。只是描述，第一次打开时才建控件。</summary>
internal sealed class SettingSection(string title, string icon = "", string description = "")
{
    private readonly List<SettingSection> _children = [];
    private readonly List<SettingBlock> _blocks = [];

    public string Title { get; } = title;
    public string Icon { get; } = icon;
    public string Description { get; } = description;
    public SettingSection? Parent { get; private set; }
    public IReadOnlyList<SettingSection> Children => _children;
    public IReadOnlyList<SettingBlock> Blocks => _blocks;

    /// <summary>从最上一级到这一级。</summary>
    public IEnumerable<SettingSection> Route => (Parent?.Route ?? Enumerable.Empty<SettingSection>()).Append(this);

    public IEnumerable<SettingSection> WithDescendants => _children.SelectMany(c => c.WithDescendants).Prepend(this);

    public SettingSection Add(SettingSection child)
    {
        child.Parent = this;
        _children.Add(child);
        _blocks.Add(new SettingEntry(child));
        return child;
    }

    public SettingSection Heading(string text)
    {
        _blocks.Add(new SettingHeading(text));
        return this;
    }

    /// <summary>各自成卡。</summary>
    public SettingSection Cards(params SettingItem[] items)
    {
        _blocks.AddRange(items.Select(item => new SettingGroup([item])));
        return this;
    }

    /// <summary>Linked Setting Cards：第一张控制后面几张的显隐或取值，共用一块底板。</summary>
    public SettingSection Linked(params SettingItem[] items)
    {
        _blocks.Add(new SettingGroup(items));
        return this;
    }

    /// <summary>自己画的一块。</summary>
    public SettingSection Own(Func<Bindings, FrameworkElement> content)
    {
        _blocks.Add(new SettingOwn(content));
        return this;
    }
}

internal abstract record SettingBlock;
/// <summary>通往下一级的一行，和卡片一起按写的先后排。</summary>
internal sealed record SettingEntry(SettingSection Section) : SettingBlock;
internal sealed record SettingHeading(string Text) : SettingBlock;
internal sealed record SettingGroup(SettingItem[] Items) : SettingBlock;
internal sealed record SettingOwn(Func<Bindings, FrameworkElement> Content) : SettingBlock;

/// <summary>一张 Setting Card。<paramref name="Control"/> 建右边的控件，用到时才调，没有就是 null；<paramref name="Details"/> 建展开后的内容。</summary>
internal sealed record SettingItem(string Icon, string Title, string Description, Func<Bindings, FrameworkElement>? Control, Func<Bindings, FrameworkElement>? Details = null)
{
    private Func<bool> _isShown = () => true;

    /// <summary>说明会变的卡片：接过写说明的办法，自己写。</summary>
    public Action<Bindings, Action<string>>? Describe { get; init; }

    /// <summary>卡片下面的几个选项，各占一行，和卡片一样用分割线隔开；只在 Linked Setting Cards 里用。</summary>
    public Func<Bindings, IEnumerable<FrameworkElement>>? Options { get; init; }

    /// <summary>没有图标和标题，内容自己画：上一张卡片打开以后露出来的输入框。只在 Linked Setting Cards 里用。</summary>
    public static SettingItem Row(Func<Bindings, FrameworkElement> content) => new("", "", "", null) { Whole = content };

    /// <summary>整张卡片自己画；<paramref name="title"/> 只给搜索用。</summary>
    public static SettingItem Drawn(string title, Func<Bindings, FrameworkElement> content) => new("", title, "", null) { Whole = content };

    public Func<Bindings, FrameworkElement>? Whole { get; private init; }

    private Action<Bindings, Action> _watch = (_, _) => { };

    /// <summary>现在该不该出现。藏着的不参与搜索。</summary>
    public bool IsShown => _isShown();

    /// <summary>只在这一项是这些值时出现；写了几个就要都满足。</summary>
    public SettingItem When<T>(Setting<T> setting, Func<T, bool> shown) => this with
    {
        _isShown = () => _isShown() && shown(setting.Value),
        _watch = (bindings, refresh) =>
        {
            _watch(bindings, refresh);
            bindings.Watch(setting, _ => refresh());
        },
    };

    /// <summary>该不该出现可能变了的时候通知。</summary>
    public void Watch(Bindings bindings, Action refresh) => _watch(bindings, refresh);
}
