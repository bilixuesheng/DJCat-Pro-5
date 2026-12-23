using DJCat.Core.AppStore;
using DJCat.Core.Home;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Store;

/// <summary>一个应用的详情：左边是它自己和主按钮，右边是它的 Application Preset。两栏各滚各的。</summary>
public sealed partial class AppDetail : UserControl
{
    private readonly StoreSession _session;

    internal AppDetail(StoreSession session)
    {
        _session = session;
        InitializeComponent();
        BackIcon.Glyph = IconLibrary.Glyph("LEFT_ARROW");
        BackButton.Click += (_, _) => Left?.Invoke();
        Work.Clicked += async () => await session.Act(App!, showUpdate: true);
    }

    internal StoreApp? App { get; private set; }
    internal event Action? Left;

    /// <summary>换一个应用从头看；同一个应用只是换成新的数据，停在原来的位置。</summary>
    internal void Show(StoreApp app)
    {
        if (App?.Id != app.Id)
        {
            IconHost.Content = null;
            LeftScroller.ChangeView(null, 0, null, true);
            RightScroller.ChangeView(null, 0, null, true);
        }
        App = app;
        NameText.Text = app.Name;
        DeveloperText.Text = $"开发者：{(app.Developer.Length > 0 ? app.Developer : "未填写")}";
        VersionText.Text = $"版本：{(app.Version.Length > 0 ? app.Version : "未填写")}";
        DescriptionText.Text = app.Description;
        Announcement.Message = app.Announcement.Trim();
        Announcement.IsOpen = Announcement.Message.Length > 0;
        Announcement.Visibility = Announcement.IsOpen ? Visibility.Visible : Visibility.Collapsed;
        NoPresets.Visibility = app.Presets.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Presets.Children.Clear();
        foreach (var preset in app.Presets) Presets.Children.Add(new PresetRow(_session, app, preset));
        ShowIcon();
        ShowWork();
    }

    internal void ShowIcon()
    {
        if (App is { } app) StoreIcon.Show(IconHost, _session.Image(app.Icon), app.Icon, 112, 72);
    }

    internal void ShowWork()
    {
        if (App is not { } app) return;
        Work.Show(_session.ButtonFor(app, showUpdate: true), app.HasUpdate);
        foreach (PresetRow row in Presets.Children) row.ShowWork();
    }
}
