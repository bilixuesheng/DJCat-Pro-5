using DJCat.App.Shell;
using DJCat.Core.AppStore;
using DJCat.Core.Home;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Store;

/// <summary>应用目录里的一个标签。</summary>
internal interface IListPage : IDisposable
{
    AppList List { get; }
}

/// <summary>应用目录：「已安装」「推荐」「全部应用」三个标签，第一次去时才建，各滚各的。</summary>
public sealed partial class CatalogPage : Page, IDisposable
{
    private readonly StoreSession _session = App.Services.Store;
    private readonly Dictionary<StoreTab, IListPage> _lists = [];
    private string _search = "";
    private StoreTab? _tab;

    public CatalogPage()
    {
        InitializeComponent();
        UpdatesIcon.Glyph = IconLibrary.Glyph("SYNC");
        Open(StoreTab.Installed);
        Pick(StoreTab.Installed);
        UpdatesButton.Click += async (_, _) => await _session.Load(report: true);
        RefreshButton.Click += async (_, _) => await _session.Load();
        _session.Changed += Refresh;
        Refresh();
    }

    /// <summary>点了一个应用，去看详情。</summary>
    internal event Action<StoreApp>? Opened;

    /// <summary>点了「清除搜索」。</summary>
    internal event Action? SearchCleared;

    internal void Search(string text)
    {
        text = text.Trim().ToLowerInvariant();
        if (text == _search) return;
        _search = text;
        foreach (var page in _lists.Values) page.List.Search(text);
    }

    private void Refresh()
    {
        UpdatesButton.IsEnabled = RefreshButton.IsEnabled = !_session.IsLoading;
        LocationBar.Message = $"「{_session.LocationFolder}」现在无法访问。插回对应的磁盘，或在「设置 › 应用 › 应用市场」里更改应用安装位置。";
        LocationBar.IsOpen = !_session.IsLocationAvailable;
        LocationBar.Visibility = LocationBar.IsOpen ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Pick(StoreTab tab) => Tabs.SelectedItem = Tabs.Items[(int)tab];

    private void OnTab(SelectorBar sender, SelectorBarSelectionChangedEventArgs e)
    {
        if (Tabs.Items.IndexOf(Tabs.SelectedItem) is >= 0 and var tab) Open((StoreTab)tab);
    }

    private void Open(StoreTab tab)
    {
        if (tab == _tab) return;
        var slide = _tab is { } from ? Navigation.Slide(isForward: tab > from) : null;
        _tab = tab;
        UpdatesButton.Visibility = tab == StoreTab.Installed ? Visibility.Visible : Visibility.Collapsed;
        Lists.Go(tab switch { StoreTab.Installed => typeof(InstalledPage), StoreTab.Recommended => typeof(RecommendedPage), _ => typeof(AllPage) }, null, slide);
        if (_lists.ContainsKey(tab)) return;
        var page = _lists[tab] = (IListPage)Lists.Content;
        page.List.Opened += app => Opened?.Invoke(app);
        page.List.SearchCleared += () => SearchCleared?.Invoke();
        page.List.BrowseRequested += () => Pick(StoreTab.All);
        if (page is RecommendedPage recommended) recommended.Banner.AppRequested += id =>
        {
            if (_session.Apps.FirstOrDefault(a => a.Id == id) is { } app) Opened?.Invoke(app);
        };
        page.List.Search(_search);
    }

    public void Dispose()
    {
        _session.Changed -= Refresh;
        foreach (var page in _lists.Values) page.Dispose();
    }
}
