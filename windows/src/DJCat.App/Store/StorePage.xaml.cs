using DJCat.App.Shell;
using DJCat.Core.AppStore;
using DJCat.Core.Home;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace DJCat.App.Store;

/// <summary>
/// 应用下载：「已安装」和「全部应用」两个列表各滚各的，点卡片进详情。状态都在 <see cref="StoreSession"/> 里，这里只画，关掉重开不丢下载。
/// </summary>
public sealed partial class StorePage : UserControl, IReleasable
{
    private readonly StoreSession _session;
    private readonly AppDetail _detail;
    private CardGrid _grid = new(); // 「全部应用」眼下的这一页
    private string _search = "";
    private int _page;
    private bool _isRecommended = true, _isFilling, _isDetailOpen;

    internal StorePage(StoreSession session)
    {
        _session = session;
        InitializeComponent();
        UpdatesIcon.Glyph = RefreshIcon.Glyph = IconLibrary.Glyph("SYNC");
        AllHost.Children.Add(_grid);
        _detail = new(session) { Visibility = Visibility.Collapsed };
        _detail.Left += LeaveDetail;
        Host.Children.Add(_detail);
        Tabs.SelectedItem = InstalledTab;
        Categories.SelectedItem = RecommendedItem;
        UpdatesButton.Click += async (_, _) => await session.Load(report: true);
        RefreshButton.Click += async (_, _) => await session.Load();
        Ads.AppRequested += id =>
        {
            if (session.Apps.FirstOrDefault(a => a.Id == id) is { } app) OpenDetail(app);
        };
        session.Changed += Refresh;
        session.WorkChanged += OnWork;
        session.ImageReady += OnImage;
        Refresh();
    }

    /// <summary>点了「清除搜索」。</summary>
    internal event Action? SearchCleared;

    /// <summary>页面又露面了：第一次加载目录；以后重新看一眼本机，自定义的安装位置可能刚插回来或者拔掉了。</summary>
    internal async void NotifyShown()
    {
        if (_session is { IsLoaded: false, IsLoading: false }) await _session.Load();
        else await _session.Reload();
    }

    internal void Search(string text)
    {
        text = text.Trim().ToLowerInvariant();
        if (text == _search) return;
        (_search, _page) = (text, 0);
        FillInstalled();
        FillAll();
    }

    private void Refresh()
    {
        UpdatesButton.IsEnabled = RefreshButton.IsEnabled = !_session.IsLoading;
        LocationBar.Message = $"「{_session.LocationFolder}」现在无法访问。插回对应的磁盘，或在「设置 › 应用 › 应用市场」里更改应用安装位置。";
        LocationBar.IsOpen = !_session.IsLocationAvailable;
        LocationBar.Visibility = Shown(LocationBar.IsOpen);
        Ads.Show(_session.Advertisements, _session.Image);
        FillInstalled();
        FillAll();
        if (!_isDetailOpen) return;
        if (_session.Apps.FirstOrDefault(a => a.Id == _detail.App!.Id) is { } app) _detail.Show(app);
        else LeaveDetail(); // 目录里撤下了，本机也没装
    }

    private void OnWork(int app)
    {
        foreach (var card in Cards().Where(c => c.App.Id == app)) card.ShowWork();
        if (_detail.App?.Id == app) _detail.ShowWork();
    }

    private void OnImage(string address)
    {
        foreach (var card in Cards().Where(c => c.App.Icon == address)) card.ShowIcon();
        if (_detail.App?.Icon == address) _detail.ShowIcon();
        Ads.Show(_session.Advertisements, _session.Image);
    }

    private IEnumerable<StoreCard> Cards() => InstalledGrid.Children.Concat(_grid.Children).Cast<StoreCard>();

    // ---- 列表 ----

    private void FillInstalled()
    {
        var (shown, count) = (StoreListing.Installed(_session.Apps, _search), StoreListing.Installed(_session.Apps, "").Length);
        InstalledTitle.Text = _search.Length > 0 ? $"已安装的软件（{shown.Length} / {count}）" : $"已安装的软件（{count}）";
        Fill(InstalledGrid, shown, isInstalledList: true);
        if (shown.Length > 0) InstalledEmpty.Visibility = Visibility.Collapsed;
        else if (count > 0) InstalledEmpty.Show("未找到匹配的已安装应用", "试试其他关键词，或清除搜索查看本机已安装的全部应用。", "清除搜索", () => SearchCleared?.Invoke());
        else InstalledEmpty.Show("还没有已安装的应用", "去全部应用看看，安装后可以在这里快速打开、更新或固定到主页。", "浏览全部应用", () => Tabs.SelectedItem = AllTab);
    }

    /// <param name="turn">换了分类或翻了页：1 往后，-1 往前，新的一页从那边滑进来；0 是原地更新。</param>
    private void FillAll(int turn = 0)
    {
        var listed = StoreListing.Listed(_session.Apps, _search, _isRecommended);
        var pages = _isRecommended ? 1 : StoreListing.Pages(listed.Length);
        _page = Math.Min(_page, pages - 1);
        StoreApp[] shown = _isRecommended ? listed : [.. listed.Skip(_page * StoreListing.PageSize).Take(StoreListing.PageSize)];

        var old = _grid;
        double? pagerWas = Pager.Visibility == Visibility.Visible ? Pager.ActualOffset.Y : null;
        if (turn != 0)
        {
            // 旧的一页挪到不占地方的一层里滑走，下面的分页条马上按新的一页摆。
            old.Width = old.ActualWidth;
            AllHost.Children.Remove(old);
            Leaving.Children.Add(old);
            AllHost.Children.Add(_grid = new());
        }
        Fill(_grid, shown, isInstalledList: false);
        _isFilling = true;
        (Pager.NumberOfPages, Pager.SelectedPageIndex) = (pages, _page);
        _isFilling = false;
        Pager.Visibility = Shown(pages > 1);
        ExplainEmpty(shown.Length == 0);
        if (turn == 0) return;

        Motion.Aside(old, _grid, turn, () => Leaving.Children.Remove(old));
        if (pagerWas is { } y && pages > 1) Motion.Glide(Pager, (float)(y - Pager.ActualOffset.Y));
        // 分类栏已经滚过去了才滚回来，新的一页从头看起；还看得见就不动。
        if (Categories.TransformToVisual(AllScroller).TransformPoint(new Point()).Y is < 0 and var above) AllScroller.ChangeView(null, AllScroller.VerticalOffset + above, null);
    }

    private void ExplainEmpty(bool isEmpty)
    {
        if (!isEmpty) AllEmpty.Visibility = Visibility.Collapsed;
        else if (_session.Apps.Any(a => a.IsListed))
        {
            if (_search.Length > 0) AllEmpty.Show("未找到匹配的应用", "试试其他关键词，或清除搜索查看全部应用。", "清除搜索", () => SearchCleared?.Invoke());
            else AllEmpty.Show("暂无推荐应用", "切换到“全部”查看所有可用的应用。", "查看全部", () => Categories.SelectedItem = EveryItem);
        }
        else if (_session.Error.Length > 0) AllEmpty.Show("应用目录加载失败", _session.Error, "重试", async () => await _session.Load());
        else if (!_session.IsLoaded) AllEmpty.Show("正在加载应用目录", "请稍候，加载完成后会显示在这里。");
        else AllEmpty.Show("暂无可用应用", "应用目录还是空的，稍后再来看看。");
    }

    /// <summary>还在的卡片接着用，焦点和按到一半的手指都不丢。</summary>
    private void Fill(CardGrid grid, StoreApp[] apps, bool isInstalledList)
    {
        var old = grid.Children.Cast<StoreCard>().ToDictionary(c => c.App.Id);
        StoreCard[] cards = [.. apps.Select(app =>
        {
            if (!old.TryGetValue(app.Id, out var card))
            {
                card = new(_session, app, isInstalledList);
                card.Opened += OpenDetail;
            }
            else card.Show(app);
            return card;
        })];
        grid.Visibility = Shown(cards.Length > 0);
        if (grid.Children.SequenceEqual(cards)) return;
        grid.Children.Clear();
        foreach (var card in cards) grid.Children.Add(card);
    }

    // ---- 切换 ----

    private void OnTab(SelectorBar sender, SelectorBarSelectionChangedEventArgs e)
    {
        var isInstalled = Tabs.SelectedItem == InstalledTab;
        UpdatesButton.Visibility = Shown(isInstalled);
        var (from, to) = isInstalled ? (AllScroller, InstalledScroller) : (InstalledScroller, AllScroller);
        if (to is { Visibility: Visibility.Visible, IsHitTestVisible: true }) return; // 本来就在这一边
        Motion.Aside(from, to, isInstalled ? -1 : 1);
    }

    private void OnCategory(SelectorBar sender, SelectorBarSelectionChangedEventArgs e)
    {
        if (_isRecommended == (Categories.SelectedItem == RecommendedItem)) return; // 构造时选上第一项也会来
        (_isRecommended, _page) = (!_isRecommended, 0);
        FillAll(_isRecommended ? -1 : 1);
    }

    private void OnPage(PipsPager sender, PipsPagerSelectedIndexChangedEventArgs e)
    {
        if (_isFilling || Pager.SelectedPageIndex == _page) return;
        var turn = Pager.SelectedPageIndex > _page ? 1 : -1;
        _page = Pager.SelectedPageIndex;
        FillAll(turn);
    }

    private void OpenDetail(StoreApp app)
    {
        _detail.Show(app);
        if (_isDetailOpen) return;
        _isDetailOpen = true;
        Motion.Drill(Catalog, _detail);
    }

    private void LeaveDetail()
    {
        if (!_isDetailOpen) return;
        _isDetailOpen = false;
        Motion.Drill(_detail, Catalog);
    }

    private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

    bool IReleasable.CanRelease => !_session.IsWorking && !_session.IsLoading;

    public void Dispose()
    {
        _session.Changed -= Refresh;
        _session.WorkChanged -= OnWork;
        _session.ImageReady -= OnImage;
        Ads.Dispose();
    }
}
