using DJCat.Core.Settings;
using DJCat.Core.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace DJCat.App.Shell;

/// <summary>深浅主题、Theme Color 和 App Font。窗口经 <see cref="Follow"/> 跟着换，当场生效。</summary>
public sealed class Theme
{
    // WinUI 控件的强调色都经这几支画笔，控件自己的资源只是它们的别名，改画笔的颜色就当场换了全部控件。
    private static readonly (string Key, Func<AccentPalette, bool, Argb> Color)[] Brushes =
    [
        ("AccentFillColorDefaultBrush", (p, dark) => p.Primary(dark)),
        ("AccentFillColorSecondaryBrush", (p, dark) => p.Primary(dark)),
        ("AccentFillColorTertiaryBrush", (p, dark) => p.Primary(dark)),
        ("AccentAAFillColorDefaultBrush", (p, dark) => p.Primary(dark)), // 时间选择器选中的那一行
        ("AccentTextFillColorPrimaryBrush", (p, dark) => dark ? p.Light3 : p.Dark2),
        ("AccentTextFillColorSecondaryBrush", (p, dark) => dark ? p.Light3 : p.Dark3),
        ("AccentTextFillColorTertiaryBrush", (p, dark) => dark ? p.Light2 : p.Dark1),
        ("SystemFillColorAttentionBrush", (p, dark) => p.Primary(dark)),
    ];

    // 控件的样式都从这里取字体。
    /// <summary>界面只有中文。每扇窗口和对话框都要说明，不然非中文的 Windows 会给一部分汉字挑日文字体，同一个词里粗细不一。</summary>
    public const string Language = "zh-CN";
    private const string FontKey = "ContentControlThemeFontFamily";

    private readonly PersonalizationSettings _settings;
    private readonly AppFont _font;
    private readonly List<WeakReference<Control>> _roots = [];

    public Theme(PersonalizationSettings settings, AppFont font)
    {
        (_settings, _font) = (settings, font);
        settings.ThemeMode.Changed += _ => EachRoot(Apply);
        settings.ThemeColorPreset.Changed += _ => ApplyColor();
        settings.CustomThemeColor.Changed += _ => ApplyColor();
        font.Changed += ApplyFont;
        ApplyColor();
        ApplyFont();
    }

    /// <summary>Theme Color 换了之后；自己画的东西据此重画。</summary>
    public event Action? ColorChanged;

    /// <summary>App Font 换了之后；按字体量过尺寸的东西据此重算。</summary>
    public event Action? FontChanged;

    public Argb Color => _settings.ThemeColor;

    public FontFamily Font { get; private set; } = null!;

    /// <summary>让这棵界面跟着主题和字体走。最外面一层要是控件，没有样式的文字才从它那里继承字体。</summary>
    public void Follow(Control root)
    {
        _roots.RemoveAll(r => !r.TryGetTarget(out _));
        _roots.Add(new(root));
        (root.FontFamily, root.Language) = (Font, Language);
        Apply(root);
    }

    private void Apply(Control root) => root.RequestedTheme = _settings.ThemeMode.Value switch
    {
        ThemeMode.Light => ElementTheme.Light,
        ThemeMode.Dark => ElementTheme.Dark,
        _ => ElementTheme.Default,
    };

    private void EachRoot(Action<Control> act)
    {
        foreach (var root in _roots) if (root.TryGetTarget(out var element)) act(element);
    }

    private void ApplyFont()
    {
        Font = new(_font.Families);
        var resources = Application.Current.Resources;
        resources[FontKey] = Font;
        foreach (var dictionary in resources.MergedDictionaries)
            foreach (var theme in dictionary.ThemeDictionaries.Values.OfType<ResourceDictionary>()) theme[FontKey] = Font;
        EachRoot(root =>
        {
            root.FontFamily = Font;
            root.RequestedTheme = root.ActualTheme == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark; // 控件只在换深浅时重新取样式里的资源；同一步里换回来，中间那样不会显示出来
            Apply(root);
        });
        FontChanged?.Invoke();
    }

    private void ApplyColor()
    {
        var palette = AccentPalette.From(Color);
        // 还没建出来的画笔（控件第一次用到时才建）从这几个颜色取值。
        var resources = Application.Current.Resources;
        foreach (var (key, color) in (ReadOnlySpan<(string, Argb)>)
            [("SystemAccentColor", palette.Accent), ("SystemAccentColorLight1", palette.Light1), ("SystemAccentColorLight2", palette.Light2), ("SystemAccentColorLight3", palette.Light3),
             ("SystemAccentColorDark1", palette.Dark1), ("SystemAccentColorDark2", palette.Dark2), ("SystemAccentColorDark3", palette.Dark3)])
            resources[key] = color.ToColor();
        foreach (var dictionary in resources.MergedDictionaries)
            foreach (var (name, dark) in (ReadOnlySpan<(string, bool)>)[("Light", false), ("Default", true)])
                if (dictionary.ThemeDictionaries.TryGetValue(name, out var found) && found is ResourceDictionary theme)
                    foreach (var (key, color) in Brushes)
                        if (theme.TryGetValue(key, out var brush) && brush is SolidColorBrush solid) solid.Color = color(palette, dark).ToColor();
        ColorChanged?.Invoke();
    }
}

internal static class Colors
{
    public static Color ToColor(this Argb c) => Color.FromArgb(c.A, c.R, c.G, c.B);
}
