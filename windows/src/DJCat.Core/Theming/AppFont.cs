using DJCat.Core.Settings;

namespace DJCat.Core.Theming;

/// <summary>装着的一款字体。</summary>
/// <param name="HasChinese">含简体中文。</param>
/// <param name="IsSymbol">符号字体，用它写名字只看得到一串图形。</param>
public sealed record InstalledFont(string Name, bool HasChinese, bool IsSymbol);

/// <summary>这台电脑上的字体。</summary>
public interface IFontCollection
{
    /// <summary>Windows 自己的界面和消息用的字体。</summary>
    InstalledFont System { get; }

    /// <summary>有没有这款字体；中文名和英文名都认。</summary>
    bool Has(string name);

    /// <summary>全部字体，按名字排好。几百款要读上一会儿，在后台调。</summary>
    IReadOnlyList<InstalledFont> All();
}

/// <summary>选字体的是哪一项设置。</summary>
public enum FontSlot { App, Latin, Cjk }

/// <summary>字体列表里的一行。</summary>
/// <param name="Value">存进设置的值。</param>
/// <param name="Families">名字用哪几款字体写。</param>
public sealed record FontChoice(string Value, string Text, string Families)
{
    public override string ToString() => Text; // 读屏软件念的是它
}

/// <summary>
/// App Font：把设置解析成一串字体名。每个字用这一串里第一款含有它的字体，所以只分得出“西文在前、中文在后”，末尾总补上默认的中文字体。
/// </summary>
public sealed class AppFont
{
    /// <summary>WinUI 自己的界面字体：西文 Segoe UI Variable（Win10 上是 Segoe UI），中文微软雅黑。</summary>
    public const string Automatic = "XamlAutoFontFamily";

    private const string Default = PersonalizationSettings.DefaultFont, System = PersonalizationSettings.SystemFont;
    private static readonly string[] DefaultLatin = ["Segoe UI Variable", "Segoe UI"], DefaultCjk = ["Microsoft YaHei UI"];

    private readonly PersonalizationSettings _settings;
    private readonly IFontCollection _fonts;

    public AppFont(PersonalizationSettings settings, IFontCollection fonts)
    {
        (_settings, _fonts) = (settings, fonts);
        Families = Resolve(settings.AppFontMode.Value, _ => null);
        settings.AppFontMode.Changed += _ => Refresh();
        foreach (var font in (Setting<string>[])[settings.AppFont, settings.LatinFont, settings.CjkFont]) font.Changed += _ => Refresh();
    }

    /// <summary>眼下用的字体，几款之间用逗号隔开。</summary>
    public string Families { get; private set; }

    /// <summary><see cref="Families"/> 换了。</summary>
    public event Action? Changed;

    public Setting<string> Setting(FontSlot slot) => slot switch { FontSlot.App => _settings.AppFont, FontSlot.Latin => _settings.LatinFont, _ => _settings.CjkFont };

    /// <summary>这一项换成 <paramref name="value"/> 的话，用的是哪几款字体。</summary>
    public string With(FontSlot slot, string value) => Resolve(slot == FontSlot.App ? FontMode.Single : FontMode.LatinAndCjk, s => s == slot ? value : null);

    /// <summary>给人看的名字。</summary>
    public string Describe(string value) => value switch
    {
        Default => Default,
        System => $"{System}（{_fonts.System.Name}）",
        _ => _fonts.Has(value) ? value : $"{value}（未安装，正在使用默认）",
    };

    /// <summary>
    /// 这一项能选哪些。中文字体只列含简体中文的；西文字体只列不含的，否则汉字也由它显示，中文字体永远不起作用。
    /// </summary>
    public IReadOnlyList<FontChoice> Choices(FontSlot slot)
    {
        List<FontChoice> choices = [new(Default, Default, With(slot, Default))];
        if (slot == FontSlot.App || slot == FontSlot.Latin && !_fonts.System.HasChinese) choices.Add(new(System, Describe(System), Join([_fonts.System.Name, .. DefaultCjk])));
        foreach (var font in _fonts.All())
            if (slot == FontSlot.App || font.HasChinese == (slot == FontSlot.Cjk))
                choices.Add(new(font.Name, font.Name, font.IsSymbol ? Automatic : Join([font.Name, .. DefaultCjk])));
        return choices;
    }

    private void Refresh()
    {
        var families = Resolve(_settings.AppFontMode.Value, _ => null);
        if (families == Families) return;
        Families = families;
        Changed?.Invoke();
    }

    private string Resolve(FontMode mode, Func<FontSlot, string?> instead)
    {
        if (mode == FontMode.Single) return Latin(FontSlot.App) is { } one ? Join([one, .. DefaultCjk]) : Automatic;
        var latin = Latin(FontSlot.Latin);
        var cjk = Value(FontSlot.Cjk) is var value and not (Default or System) && _fonts.Has(value) ? value : null;
        if (latin is null && cjk is null) return Automatic;
        return Join([.. latin is null ? DefaultLatin : [latin], .. cjk is null ? [] : (string[])[cjk], .. DefaultCjk]);

        string Value(FontSlot slot) => instead(slot) ?? Setting(slot).Value;
        string? Latin(FontSlot slot) => Value(slot) switch
        {
            Default => null,
            System => _fonts.System.Name,
            var name => _fonts.Has(name) ? name : null,
        };
    }

    private static string Join(IEnumerable<string> families) => string.Join(", ", families.Distinct(StringComparer.OrdinalIgnoreCase));
}
