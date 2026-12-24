using DJCat.App.Shell;
using DJCat.Core.AppStore;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace DJCat.App.Store;

/// <summary>应用下载：目录和应用详情两级。状态都在 <see cref="StoreSession"/> 里，这里几页只画，关掉重开不丢下载。</summary>
public sealed partial class StorePage : Page, IReleasable, ILeveled
{
    private readonly StoreSession _session = App.Services.Store;
    private readonly CatalogPage _catalog;
    private AppDetail? _detail; // 开着的详情

    public StorePage()
    {
        InitializeComponent();
        _catalog = Levels.Show<CatalogPage>();
        _catalog.Opened += OpenDetail;
        _catalog.SearchCleared += () => SearchCleared?.Invoke();
        _session.Changed += Refresh;
        _session.WorkChanged += OnWork;
        _session.ImageReady += OnImage;
    }

    /// <summary>点了「清除搜索」。</summary>
    internal event Action? SearchCleared;

    /// <summary>页面又露面了：第一次加载目录；以后重新看一眼本机，自定义的安装位置可能刚插回来或者拔掉了。</summary>
    internal async void NotifyShown()
    {
        if (_session is { IsLoaded: false, IsLoading: false }) await _session.Load();
        else await _session.Reload();
    }

    internal void Search(string text) => _catalog.Search(text);

    private void OpenDetail(StoreApp app)
    {
        _detail = Levels.Show<AppDetail>(new DrillInNavigationTransitionInfo());
        _detail.Show(app);
        LevelChanged?.Invoke();
    }

    bool ILeveled.IsInside => _detail is not null;
    public event Action? LevelChanged;
    void ILeveled.GoUp() => LeaveDetail();

    private void LeaveDetail()
    {
        if (_detail is null) return;
        _detail = null;
        Levels.GoBack(new DrillInNavigationTransitionInfo());
        LevelChanged?.Invoke();
    }

    private void Refresh()
    {
        if (_detail is null) return;
        if (_session.Apps.FirstOrDefault(a => a.Id == _detail.App!.Id) is { } app) _detail.Show(app);
        else LeaveDetail(); // 目录里撤下了，本机也没装
    }

    private void OnWork(int app)
    {
        if (_detail?.App?.Id == app) _detail.ShowWork();
    }

    private void OnImage(string address)
    {
        if (_detail?.App?.Icon == address) _detail.ShowIcon();
    }

    bool IReleasable.CanRelease => !_session.IsWorking && !_session.IsLoading;

    public void Dispose()
    {
        _session.Changed -= Refresh;
        _session.WorkChanged -= OnWork;
        _session.ImageReady -= OnImage;
        _catalog.Dispose();
    }
}
