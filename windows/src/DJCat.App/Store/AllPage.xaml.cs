using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Store;

/// <summary>「全部应用」：目录里的每一个，只管下载和打开。</summary>
public sealed partial class AllPage : Page, IListPage
{
    public AllPage()
    {
        InitializeComponent();
        Apps.Start(StoreTab.All);
    }

    AppList IListPage.List => Apps;

    public void Dispose() => Apps.Dispose();
}
