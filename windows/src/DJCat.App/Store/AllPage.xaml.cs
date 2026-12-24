using DJCat.App.Shell;
using DJCat.Core.AppStore;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace DJCat.App.Store;

/// <summary>「全部应用」：广告、推荐和分页的目录，只管下载和打开。</summary>
public sealed partial class AllPage : Page, IDisposable
{
    private readonly StoreSession _session = App.Services.Store;
    private CardGrid _cards = new(); // 眼下的这一页
    private string _search = "";
    private int _page;
    private bool _isRecommended = true, _isFilling;

    public AllPage()
    {
        InitializeComponent();
        Turner.Show(_cards);
        Categories.SelectedItem = RecommendedItem;
        Ads.AppRequested += id =>
        {
            if (_session.Apps.FirstOrDefault(a => a.Id == id) is { } app) Opened?.Invoke(app);
        };
        _session.Changed += Refresh;
        _session.WorkChanged += OnWork;
        _session.ImageReady += OnImage;
        Refresh();
    }

    internal event Action<StoreApp>? Opened;
    internal event Action? SearchCleared;

    internal void Search(string text)
    {
        (_search, _page) = (text, 0);
        Fill();
    }

    private void Refresh()
    {
        Ads.Show(_session.Advertisements, _session.Image);
        Fill();
    }

    private void OnWork(int app) => _cards.ShowWork(app);

    private void OnImage(string address)
    {
        _cards.ShowIcon(address);
        Ads.Show(_session.Advertisements, _session.Image);
    }

    /// <param name="turn">换了分类或翻了页：1 往后，-1 往前，新的一页从那边滑进来；0 是原地更新。</param>
    private void Fill(int turn = 0)
    {
        var listed = StoreListing.Listed(_session.Apps, _search, _isRecommended);
        var pages = _isRecommended ? 1 : StoreListing.Pages(listed.Length);
        _page = Math.Min(_page, pages - 1);
        StoreApp[] shown = _isRecommended ? listed : [.. listed.Skip(_page * StoreListing.PageSize).Take(StoreListing.PageSize)];

        if (turn != 0) Turner.Show(_cards = new(), Navigation.Slide(isForward: turn > 0));
        _cards.Fill(shown, app =>
        {
            var card = new StoreCard(_session, app, isInstalledList: false);
            card.Opened += opened => Opened?.Invoke(opened);
            return card;
        });
        _isFilling = true;
        (Pager.NumberOfPages, Pager.SelectedPageIndex) = (pages, _page);
        _isFilling = false;
        Pager.Visibility = pages > 1 ? Visibility.Visible : Visibility.Collapsed;
        ExplainEmpty(shown.Length == 0);
        if (turn == 0) return;

        // 分类栏已经滚过去了才滚回来，新的一页从头看起；还看得见就不动。
        if (Categories.TransformToVisual(Scroller).TransformPoint(new Point()).Y is < 0 and var above) Scroller.ChangeView(null, Scroller.VerticalOffset + above, null);
    }

    private void ExplainEmpty(bool isEmpty)
    {
        if (!isEmpty) Empty.Visibility = Visibility.Collapsed;
        else if (_session.Apps.Any(a => a.IsListed))
        {
            if (_search.Length > 0) Empty.Show("未找到匹配的应用", "试试其他关键词，或清除搜索查看全部应用。", "清除搜索", () => SearchCleared?.Invoke());
            else Empty.Show("暂无推荐应用", "切换到“全部”查看所有可用的应用。", "查看全部", () => Categories.SelectedItem = EveryItem);
        }
        else if (_session.Error.Length > 0) Empty.Show("应用目录加载失败", _session.Error, "重试", async () => await _session.Load());
        else if (!_session.IsLoaded) Empty.Show("正在加载应用目录", "请稍候，加载完成后会显示在这里。");
        else Empty.Show("暂无可用应用", "应用目录还是空的，稍后再来看看。");
    }

    private void OnCategory(SelectorBar sender, SelectorBarSelectionChangedEventArgs e)
    {
        if (_isRecommended == (Categories.SelectedItem == RecommendedItem)) return; // 构造时选上第一项也会来
        (_isRecommended, _page) = (!_isRecommended, 0);
        Fill(_isRecommended ? -1 : 1);
    }

    private void OnPage(PipsPager sender, PipsPagerSelectedIndexChangedEventArgs e)
    {
        if (_isFilling || Pager.SelectedPageIndex == _page) return;
        var turn = Pager.SelectedPageIndex > _page ? 1 : -1;
        _page = Pager.SelectedPageIndex;
        Fill(turn);
    }

    public void Dispose()
    {
        _session.Changed -= Refresh;
        _session.WorkChanged -= OnWork;
        _session.ImageReady -= OnImage;
        Ads.Dispose();
    }
}
