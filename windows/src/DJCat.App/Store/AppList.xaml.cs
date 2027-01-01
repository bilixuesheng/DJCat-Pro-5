using DJCat.Core.AppStore;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Store;

/// <summary>应用市场的几个标签，从左到右。</summary>
internal enum StoreTab { Installed, Recommended, All }

/// <summary>一个标签里的应用卡片，空着时说明为什么。</summary>
public sealed partial class AppList : UserControl, IDisposable
{
    private readonly StoreSession _session = App.Services.Store;
    private StoreTab _tab;
    private string _search = "";

    public AppList() => InitializeComponent();

    /// <summary>点了一个应用，去看详情。</summary>
    internal event Action<StoreApp>? Opened;

    /// <summary>点了「清除搜索」。</summary>
    internal event Action? SearchCleared;

    /// <summary>这里空着，点了去「全部应用」看看。</summary>
    internal event Action? BrowseRequested;

    /// <summary>放哪个标签的应用，以后自己跟着变。</summary>
    internal void Start(StoreTab tab)
    {
        _tab = tab;
        CountText.Visibility = tab == StoreTab.Installed ? Visibility.Visible : Visibility.Collapsed;
        _session.Changed += Refresh;
        _session.WorkChanged += Cards.ShowWork;
        _session.ImageReady += Cards.ShowIcon;
        Refresh();
    }

    internal void Search(string text)
    {
        _search = text;
        Refresh();
    }

    private void Refresh()
    {
        var isInstalled = _tab == StoreTab.Installed;
        var shown = List(_search);
        Cards.Fill(shown, app =>
        {
            var card = new StoreCard(_session, app, isInstalled);
            card.Opened += opened => Opened?.Invoke(opened);
            return card;
        });
        var count = isInstalled ? List("").Length : 0;
        CountText.Text = _search.Length > 0 ? $"已安装的软件（{shown.Length} / {count}）" : $"已安装的软件（{count}）";
        if (shown.Length > 0) Empty.Hide();
        else if (!isInstalled) ExplainCatalog();
        else if (count > 0) Empty.Show("未找到匹配的已安装应用", "试试其他关键词，或清除搜索查看本机已安装的全部应用。", "清除搜索", () => SearchCleared?.Invoke());
        else Empty.Show("还没有已安装的应用", "去全部应用看看，安装后可以在这里快速打开、更新或固定到主页。", "浏览全部应用", () => BrowseRequested?.Invoke());

        StoreApp[] List(string search) => isInstalled ? StoreListing.Installed(_session.Apps, search) : StoreListing.Listed(_session.Apps, search, _tab == StoreTab.Recommended);
    }

    private void ExplainCatalog()
    {
        if (_session.Apps.Any(a => a.IsListed))
        {
            if (_search.Length > 0) Empty.Show("未找到匹配的应用", "试试其他关键词，或清除搜索查看全部应用。", "清除搜索", () => SearchCleared?.Invoke());
            else Empty.Show("暂无推荐应用", "切换到“全部应用”查看所有可用的应用。", "查看全部", () => BrowseRequested?.Invoke());
        }
        else if (_session.Error.Length > 0) Empty.Show("应用目录加载失败", _session.Error, "重试", async () => await _session.Load());
        else if (!_session.IsLoaded) Empty.ShowLoading("正在加载应用目录", "请稍候，加载完成后会显示在这里。");
        else Empty.Show("暂无可用应用", "应用目录还是空的，稍后再来看看。");
    }

    public void Dispose()
    {
        _session.Changed -= Refresh;
        _session.WorkChanged -= Cards.ShowWork;
        _session.ImageReady -= Cards.ShowIcon;
    }
}
