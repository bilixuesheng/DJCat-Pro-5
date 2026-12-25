using DJCat.Core.Tray;
using DJCat.Platform;

namespace DJCat.App.Shell;

/// <summary>跟着设置换的系统图标，窗口和托盘各一个。图标由它放掉。</summary>
internal sealed partial class LiveIcon : IDisposable
{
    private readonly AppIcons _icons;
    private readonly Func<string> _wanted;
    private readonly Action<SystemIcon> _show;
    private SystemIcon? _icon;
    private string? _file; // 正在用或正在读的那个文件，null 是不再要了

    /// <param name="wanted">眼下该用哪个图片文件。</param>
    /// <param name="show">换上新图标；返回以后旧的就放掉了。</param>
    public LiveIcon(AppIcons icons, Func<string> wanted, Action<SystemIcon> show)
    {
        (_icons, _wanted, _show, _file) = (icons, wanted, show, "");
        icons.Changed += Refresh;
        Refresh();
    }

    private async void Refresh()
    {
        if (_wanted() is var file && file == _file) return;
        _file = file;
        var icon = await SystemIcon.Load(file, _icons.Default);
        if (_file != file)
        {
            icon.Dispose(); // 读的时候又换了一张，或者已经不要了
            return;
        }
        _show(icon);
        _icon?.Dispose();
        _icon = icon;
    }

    public void Dispose()
    {
        _icons.Changed -= Refresh;
        _file = null;
        _icon?.Dispose();
        _icon = null;
    }
}
