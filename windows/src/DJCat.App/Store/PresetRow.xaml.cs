using DJCat.Core.AppStore;
using DJCat.Core.Home;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Store;

/// <summary>详情页里的一个 Application Preset：打开它，或者固定到主页。</summary>
public sealed partial class PresetRow : UserControl
{
    private readonly StoreSession _session;
    private readonly StoreApp _app;
    private readonly StorePreset _preset;

    internal PresetRow(StoreSession session, StoreApp app, StorePreset preset)
    {
        (_session, _app, _preset) = (session, app, preset);
        InitializeComponent();
        (OpenIcon.Glyph, PinIcon.Glyph) = (IconLibrary.Glyph("PLAY"), IconLibrary.Glyph("PIN"));
        (TitleText.Text, DescriptionText.Text) = (preset.Title, preset.Description);
        DescriptionText.Visibility = preset.Description.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(OpenButton, "打开预设" + preset.Title);
        OpenButton.Click += async (_, _) => await session.Open(app, preset);
        PinButton.Click += (_, _) =>
        {
            session.TogglePin(app, preset);
            ShowWork();
        };
        ShowWork();
    }

    internal void ShowWork()
    {
        var (busy, pinned, available) = (_session.IsBusy(_app.Id), _session.IsPinned(_app.Id, _preset.Id), _app.Installed?.ActionFor(_preset) is not null);
        OpenButton.IsEnabled = available && !busy;
        PinButton.IsEnabled = pinned || available && !busy;
        PinButton.IsChecked = pinned;
        var hint = pinned ? "取消固定" : available ? "固定到主页" : _app.Installed is null ? "请先安装应用" : "请先更新应用";
        ToolTipService.SetToolTip(PinButton, hint);
        AutomationProperties.SetName(PinButton, hint + _preset.Title);
    }
}
