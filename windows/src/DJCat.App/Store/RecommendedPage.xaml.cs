using DJCat.Core.AppStore;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Store;

/// <summary>「推荐」：广告和推荐的应用。</summary>
public sealed partial class RecommendedPage : Page, IListPage
{
    private readonly StoreSession _session = App.Services.Store;

    public RecommendedPage()
    {
        InitializeComponent();
        Apps.Start(StoreTab.Recommended);
        _session.Changed += ShowAds;
        _session.ImageReady += OnImage;
        ShowAds();
    }

    AppList IListPage.List => Apps;
    internal AdBanner Banner => Ads;

    private void OnImage(string address) => ShowAds();

    private void ShowAds() => Ads.Show(_session.Advertisements, _session.Image);

    public void Dispose()
    {
        _session.Changed -= ShowAds;
        _session.ImageReady -= OnImage;
        Ads.Dispose();
        Apps.Dispose();
    }
}
