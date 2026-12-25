using DJCat.Core.Settings;

namespace DJCat.Core.Tray;

/// <summary>Application Icon 和 Tray Icon 眼下是哪个图片文件。自定义的图片不在了就退回跟随，不让图标变成空白。</summary>
public sealed class AppIcons
{
    private readonly PersonalizationSettings _app;
    private readonly TraySettings _tray;
    private readonly string _cat;

    /// <param name="assets">随程序发布的 logo.ico 和 logo_cat.png 所在的文件夹。</param>
    public AppIcons(PersonalizationSettings app, TraySettings tray, string assets)
    {
        (_app, _tray, Default, _cat) = (app, tray, Path.Combine(assets, "logo.ico"), Path.Combine(assets, "logo_cat.png"));
        foreach (var source in (Setting<ImageSource>[])[app.ApplicationIconSource, tray.IconSource]) source.Changed += _ => Changed?.Invoke();
        foreach (var path in (Setting<string>[])[app.ApplicationIconPath, tray.IconPath]) path.Changed += _ => Changed?.Invoke();
    }

    public string Default { get; }

    /// <summary>主窗口的图标。</summary>
    public string App => Custom(_app.ApplicationIconSource, _app.ApplicationIconPath) ?? Default;

    /// <summary>系统托盘的图标。</summary>
    public string Tray => Custom(_tray.IconSource, _tray.IconPath) ?? App;

    /// <summary>托盘菜单里“主页”的图标：和托盘图标一样，只是默认时用猫的图标。</summary>
    public string TrayHome => Tray is var icon && icon != Default ? icon : _cat;

    /// <summary>可能换了图标。</summary>
    public event Action? Changed;

    private static string? Custom(Setting<ImageSource> source, Setting<string> path) => source.Value == ImageSource.Custom && File.Exists(path.Value) ? path.Value : null;
}
