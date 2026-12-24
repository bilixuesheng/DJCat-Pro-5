using DJCat.Core.AppStore;
using DJCat.Core.Home;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Store;

/// <summary>列表里的一个应用：点卡片看详情，按钮直接下载或打开。</summary>
public sealed partial class StoreCard : UserControl
{
    private readonly StoreSession _session;
    private readonly bool _isInstalledList;
    private StoreApp _app;

    /// <param name="isInstalledList">在「已安装」里：能更新、固定和卸载；「全部应用」里只管下载和打开。</param>
    internal StoreCard(StoreSession session, StoreApp app, bool isInstalledList)
    {
        (_session, _app, _isInstalledList) = (session, app, isInstalledList);
        InitializeComponent();
        (PinIcon.Glyph, RemoveIcon.Glyph) = (IconLibrary.Glyph("PIN"), IconLibrary.Glyph("DELETE"));
        PinButton.Visibility = PinSpace.Visibility = RemoveButton.Visibility = isInstalledList ? Visibility.Visible : Visibility.Collapsed;
        CountText.Visibility = isInstalledList ? Visibility.Collapsed : Visibility.Visible;
        foreach (var text in (TextBlock[])[NameText, DescriptionText])
            text.IsTextTrimmedChanged += (_, _) => ToolTipService.SetToolTip(text, text.IsTextTrimmed ? text.Text : null);
        Face.Click += (_, _) => Opened?.Invoke(_app);
        Work.Clicked += async () => await _session.Act(_app, _isInstalledList);
        PinButton.Click += (_, _) =>
        {
            _session.TogglePin(_app);
            ShowWork(); // 点一下自己会翻面，照设置里的摆回来
        };
        RemoveButton.Click += async (_, _) => await _session.Uninstall(_app);
        Show(app);
    }

    internal StoreApp App => _app;
    internal event Action<StoreApp>? Opened;

    internal void Show(StoreApp app)
    {
        _app = app;
        (NameText.Text, DescriptionText.Text, CountText.Text) = (app.Name, app.Description, $"已下载 {app.Downloads:N0} 次");
        AutomationProperties.SetName(Face, app.Name);
        AutomationProperties.SetName(RemoveButton, "卸载" + app.Name);
        ShowIcon();
        ShowWork();
    }

    internal void ShowIcon() => StoreIcon.Show(IconHost, _session.Image(_app.Icon), _app.Icon, 54, 32);

    /// <summary>按钮跟上现在在做的事和固定状态。</summary>
    internal void ShowWork()
    {
        Work.Show(_session.ButtonFor(_app, _isInstalledList), _app.HasUpdate);
        if (!_isInstalledList) return;
        var (busy, pinned, pinnable) = (_session.IsBusy(_app.Id), _session.IsPinned(_app.Id), _app.Installed?.OpenAction is not null);
        RemoveButton.IsEnabled = !busy;
        PinButton.IsEnabled = pinned || pinnable && !busy;
        PinButton.IsChecked = pinned;
        var hint = pinned ? "取消固定" : pinnable ? "固定到主页" : "该软件未配置打开动作";
        ToolTipService.SetToolTip(PinButton, hint);
        AutomationProperties.SetName(PinButton, hint);
    }
}
