using DJCat.Core.AppStore;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Store;

/// <summary>「已安装」：本机装了的应用，能更新、固定和卸载。</summary>
public sealed partial class InstalledPage : Page, IDisposable
{
    private readonly StoreSession _session = App.Services.Store;
    private string _search = "";

    public InstalledPage()
    {
        InitializeComponent();
        _session.Changed += Refresh;
        _session.WorkChanged += Cards.ShowWork;
        _session.ImageReady += Cards.ShowIcon;
        Refresh();
    }

    internal event Action<StoreApp>? Opened;
    internal event Action? SearchCleared;

    /// <summary>一个都没装，点了「浏览全部应用」。</summary>
    internal event Action? BrowseRequested;

    internal void Search(string text)
    {
        _search = text;
        Refresh();
    }

    private void Refresh()
    {
        var (shown, count) = (StoreListing.Installed(_session.Apps, _search), StoreListing.Installed(_session.Apps, "").Length);
        CountText.Text = _search.Length > 0 ? $"已安装的软件（{shown.Length} / {count}）" : $"已安装的软件（{count}）";
        Cards.Fill(shown, app =>
        {
            var card = new StoreCard(_session, app, isInstalledList: true);
            card.Opened += opened => Opened?.Invoke(opened);
            return card;
        });
        if (shown.Length > 0) Empty.Visibility = Visibility.Collapsed;
        else if (count > 0) Empty.Show("未找到匹配的已安装应用", "试试其他关键词，或清除搜索查看本机已安装的全部应用。", "清除搜索", () => SearchCleared?.Invoke());
        else Empty.Show("还没有已安装的应用", "去全部应用看看，安装后可以在这里快速打开、更新或固定到主页。", "浏览全部应用", () => BrowseRequested?.Invoke());
    }

    public void Dispose()
    {
        _session.Changed -= Refresh;
        _session.WorkChanged -= Cards.ShowWork;
        _session.ImageReady -= Cards.ShowIcon;
    }
}
