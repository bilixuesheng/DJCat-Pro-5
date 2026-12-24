using System.Runtime.InteropServices;
using DJCat.Core.Theming;
using Windows.Win32;
using Windows.Win32.Graphics.DirectWrite;
using Windows.Win32.UI.WindowsAndMessaging;

namespace DJCat.Platform;

/// <summary>Windows 里装着的字体，名字有中文的用中文。每次都单独打开一份：这些对象不能换到别的线程上用，共用的那份在哪个线程上先打开就归哪个线程。</summary>
public sealed class SystemFonts : IFontCollection
{
    private readonly Lazy<InstalledFont> _system = new(Message);

    public InstalledFont System => _system.Value;

    public bool Has(string name) => Find(Open(), name) is not null;

    public IReadOnlyList<InstalledFont> All()
    {
        var fonts = Open();
        var all = new List<InstalledFont>();
        for (uint i = 0; i < fonts.GetFontFamilyCount(); i++)
        {
            fonts.GetFontFamily(i, out var family);
            all.Add(Describe(family));
        }
        all.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        return all;
    }

    private static unsafe IDWriteFontCollection Open()
    {
        var id = typeof(IDWriteFactory).GUID;
        PInvoke.DWriteCreateFactory(DWRITE_FACTORY_TYPE.DWRITE_FACTORY_TYPE_ISOLATED, &id, out var factory).ThrowOnFailure();
        ((IDWriteFactory)factory).GetSystemFontCollection(out var fonts, false);
        return fonts;
    }

    private static IDWriteFontFamily? Find(IDWriteFontCollection fonts, string name)
    {
        fonts.FindFamilyName(name, out var index, out var exists);
        if (!exists) return null;
        fonts.GetFontFamily(index, out var family);
        return family;
    }

    private static InstalledFont Message()
    {
        var metrics = new NONCLIENTMETRICSW { cbSize = (uint)Marshal.SizeOf<NONCLIENTMETRICSW>() };
        unsafe { PInvoke.SystemParametersInfo(SYSTEM_PARAMETERS_INFO_ACTION.SPI_GETNONCLIENTMETRICS, metrics.cbSize, &metrics, 0); }
        var name = metrics.lfMessageFont.lfFaceName.ToString();
        return Find(Open(), name) is { } family ? Describe(family) with { Name = name } : new(name, false, false);
    }

    private static InstalledFont Describe(IDWriteFontFamily family)
    {
        family.GetFirstMatchingFont(DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_NORMAL, DWRITE_FONT_STRETCH.DWRITE_FONT_STRETCH_NORMAL, DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_NORMAL, out var font);
        return new(Name(family), "们这说".All(Has), font.IsSymbolFont()); // 这几个字只有简体字库才有，日文和繁体字体没有

        bool Has(char c)
        {
            font.HasCharacter(c, out var exists);
            return exists;
        }
    }

    private static unsafe string Name(IDWriteFontFamily family)
    {
        family.GetFamilyNames(out var names);
        uint index = 0;
        foreach (var locale in (string[])["zh-cn", "en-us"])
        {
            names.FindLocaleName(locale, out index, out var exists);
            if (exists) break;
            index = 0;
        }
        names.GetStringLength(index, out var length);
        var text = new char[length + 1];
        fixed (char* p = text) names.GetString(index, p, length + 1);
        return new(text, 0, (int)length);
    }
}
