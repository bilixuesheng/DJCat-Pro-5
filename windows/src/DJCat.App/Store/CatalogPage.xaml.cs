using DJCat.App.Shell;
using DJCat.Core.AppStore;
using DJCat.Core.Home;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Store;

/// <summary>应用目录：「已安装」和「全部应用」两个列表各滚各的。</summary>
public sealed partial class CatalogPage : Page, IDisposable
{
    private readonly StoreSession _session = App.Services.Store;
    private readonly InstalledPage _installed;
    private AllPage? _all;
    private string _search = "";
    private bool _isInstalled = true;

    public CatalogPage()
    {
        InitializeComponent();
        Dialogs.Bold(LocationBar);
        UpdatesIcon.Glyph = RefreshIcon.Glyph = IconLibrary.Glyph("SYNC");
        _installed = Lists.Show<InstalledPage>();
        _installed.Opened += app => Opened?.Invoke(app);
        _installed.SearchCleared += () => SearchCleared?.Invoke();
        _installed.BrowseRequested += () => Tabs.SelectedItem = AllTab;
        Tabs.SelectedItem = InstalledTab;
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
        _installed.Search(text);
        _all?.Search(text);
    }

    private void Refresh()
    {
        UpdatesButton.IsEnabled = RefreshButton.IsEnabled = !_session.IsLoading;
        LocationBar.Message = $"「{_session.LocationFolder}」现在无法访问。插回对应的磁盘，或在「设置 › 应用 › 应用市场」里更改应用安装位置。";
        LocationBar.IsOpen = !_session.IsLocationAvailable;
        LocationBar.Visibility = LocationBar.IsOpen ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnTab(SelectorBar sender, SelectorBarSelectionChangedEventArgs e)
    {
        if (_isInstalled == (Tabs.SelectedItem == InstalledTab)) return; // 构造时选上第一项也会来
        _isInstalled = !_isInstalled;
        UpdatesButton.Visibility = _isInstalled ? Visibility.Visible : Visibility.Collapsed;
        if (_isInstalled) Lists.Show<InstalledPage>(Navigation.Slide(isForward: false));
        else
        {
            var all = Lists.Show<AllPage>(Navigation.Slide(isForward: true));
            if (_all is not null) return;
            _all = all;
            all.Opened += app => Opened?.Invoke(app);
            all.SearchCleared += () => SearchCleared?.Invoke();
            all.Search(_search);
        }
    }

    public void Dispose()
    {
        _session.Changed -= Refresh;
        _installed.Dispose();
        _all?.Dispose();
    }
}
