using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Store;

/// <summary>「已安装」：本机装了的应用，能更新、固定和卸载。</summary>
public sealed partial class InstalledPage : Page, IListPage
{
    public InstalledPage()
    {
        InitializeComponent();
        Apps.Start(StoreTab.Installed);
    }

    AppList IListPage.List => Apps;

    public void Dispose() => Apps.Dispose();
}
