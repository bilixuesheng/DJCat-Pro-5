using DJCat.App.Preferences;
using DJCat.App.Shell;
using DJCat.Core.AI;
using DJCat.Core.Home;
using DJCat.Core.Markdown;
using DJCat.Core.Projection;
using DJCat.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace DJCat.App.Projection;

/// <summary>
/// 写要投送的标题和正文。标题记在设置里，下次还在；正文投送完就清空，要找回来用「导入」。
/// 勾了「整理并投送」时，点投送先让 AI 整理成 Markdown，整理完自动投送。
/// </summary>
public sealed partial class ProjectionEditor : Page, IReleasable
{
    private readonly Bindings _bindings = new();
    private readonly ProjectionSettings _settings = App.Services.Settings.Projection;
    private readonly ContentPaster _paster;
    private readonly LiveConversion _live;
    private readonly QuotaWatch _quota;
    private bool _disposed;

    public ProjectionEditor()
    {
        InitializeComponent();
        (ImportIcon.Glyph, PasteIcon.Glyph, PictureIcon.Glyph, ProjectIcon.Glyph) = (IconLibrary.Glyph("DOCUMENT"), IconLibrary.Glyph("PASTE"), IconLibrary.Glyph("PHOTO"), IconLibrary.Glyph("SEND"));
        TitleInput.Text = _settings.Title.Value;
        _paster = new(ContentInput, DropArea, App.Services.Pasted, () => _settings.MarkdownEnabled.Value, hint => Hinted?.Invoke("粘贴", hint, 3));
        _live = new(ContentInput, Glow);
        _quota = new(() => Organizes && Bindings.IsVisible(this), Refresh);
        _bindings.Follow(_settings.MarkdownEnabled, on => MarkdownBox.IsChecked = on);
        _bindings.Follow(_settings.OrganizeMarkdown, on => OrganizeBox.IsChecked = on);
        foreach (var setting in new[] { _settings.MarkdownEnabled, _settings.OrganizeMarkdown }) _bindings.Watch(setting, _ =>
        {
            Refresh();
            NotifyShown();
        });
        MarkdownBox.Click += (_, _) => _settings.MarkdownEnabled.Value = MarkdownBox.IsChecked is true;
        OrganizeBox.Click += (_, _) => _settings.OrganizeMarkdown.Value = OrganizeBox.IsChecked is true;
        Loaded += (_, _) => NotifyShown();
        Refresh();
    }

    /// <summary>没有写了还没投送的正文，也不在整理；标题存在设置里。</summary>
    bool IReleasable.CanRelease => !_live.IsRunning && Written.Trim().Length == 0;

    public void Dispose()
    {
        _disposed = true;
        _live.Cancel();
        _quota.Stop();
        SaveTitle();
        _bindings.Dispose();
    }

    /// <summary>这一页露出来了。</summary>
    internal void NotifyShown()
    {
        if (Organizes) _quota.Start();
    }

    private bool Organizes => _settings.MarkdownEnabled.Value && _settings.OrganizeMarkdown.Value;

    /// <summary>哪些能点、按钮上写什么。整理期间只留「取消」：正文和标题都已经定下来了。</summary>
    private void Refresh()
    {
        var (markdown, idle) = (_settings.MarkdownEnabled.Value, !_live.IsRunning);
        ContentInput.PlaceholderText = markdown ? "支持 Markdown 语法" : "在此输入要投送的正文";
        OrganizeBox.Visibility = markdown ? Visibility.Visible : Visibility.Collapsed;
        foreach (var control in (Control[])[TitleInput, OrganizeBox, MarkdownBox, ImportButton, PasteButton]) control.IsEnabled = idle;
        PictureButton.IsEnabled = AIButton.IsEnabled = idle && markdown;
        AIIcon.Opacity = AIButton.IsEnabled ? 1 : 0.36; // 图片不会自己变灰，淡到和按钮上的字一样
        ProjectText.Text = !idle ? "取消" : !Organizes ? "投送" : _quota.IsShort ? "投送（额度不足）" : "整理并投送";
        AutomationProperties.SetName(ProjectButton, ProjectText.Text);
        OrganizingChanged?.Invoke();
    }

    /// <summary>窗口窄的时候，按钮上的字少写几个。</summary>
    private void OnToolsResized(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 640;
        AIText.Text = narrow ? "AI 整理" : "AI 整理 Markdown";
        ProjectButton.MinWidth = narrow ? 120 : 200;
    }

    /// <summary>点了「投送」。</summary>
    internal event Action<ProjectionSnapshot>? Submitted;

    /// <summary>正在整理：这时不能返回。</summary>
    internal bool IsOrganizing => _live.IsRunning;

    internal event Action? OrganizingChanged;

    /// <summary>贴不了、整理不了，要告诉用户为什么：标题、原因和显示几秒。</summary>
    internal event Action<string, string, int>? Hinted;

    /// <summary>没整理成的原因。</summary>
    internal event Action<string>? ConversionFailed;

    internal void ClearContent() => ContentInput.Text = "";

    internal void Fill(ProjectionSnapshot snapshot)
    {
        TitleInput.Text = snapshot.Title;
        if (Written != snapshot.Content) ContentInput.Text = snapshot.Content; // 没变就不碰，光标和撤销都还在
        _settings.MarkdownEnabled.Value = snapshot.IsMarkdown;
    }

    private string Written => ContentInput.Text.ReplaceLineEndings("\n");

    private void SaveTitle() => _settings.Title.Value = TitleInput.Text;

    private void OnTitleLeft(object sender, RoutedEventArgs e) => SaveTitle();

    /// <summary>要返回了：正文清空，还写着东西就先问一句。说不退就是假。</summary>
    internal async Task<bool> Discard()
    {
        if (Written.Trim().Length > 0 && !await Dialogs.Ask(this, "未投送内容", "您还有内容未投送，是否退出？", "退出")) return false;
        SaveTitle();
        ClearContent();
        return true;
    }

    private void OnImportOpening(object sender, object e)
    {
        ImportMenu.Items.Clear();
        foreach (var template in ProjectionTemplate.All) Add(template.Name, "DOCUMENT", template.Fill(_settings.MarkdownEnabled.Value));
        Add("上次投送内容", "HISTORY", new ProjectionRecord(_settings).Last);

        void Add(string text, string icon, ProjectionSnapshot? snapshot)
        {
            var item = new MenuFlyoutItem { Text = text, IsEnabled = snapshot is not null, Icon = new FontIcon { Glyph = IconLibrary.Glyph(icon) } };
            item.Click += (_, _) => Fill(snapshot!);
            ImportMenu.Items.Add(item);
        }
    }

    private void OnPaste(object sender, RoutedEventArgs e) => _paster.FromClipboard();

    private async void OnInsertPictures(object sender, RoutedEventArgs e)
    {
        var files = await Items.Pick(PictureButton, async window =>
        {
            var picker = new FileOpenPicker(window);
            foreach (var type in ImageAddress.Extensions) picker.FileTypeFilter.Add(type);
            return await picker.PickMultipleFilesAsync();
        });
        if (files is { Count: > 0 }) _paster.InsertPictures(files.Select(file => file.Path));
        ContentInput.Focus(FocusState.Programmatic);
    }

    private async void OnConvert(object sender, RoutedEventArgs e)
    {
        if (await ConversionDialog.Show(this, Written) is { } result) ContentInput.Text = result;
        if (Organizes) _quota.Ask();
    }

    private async void OnProject(object sender, RoutedEventArgs e)
    {
        SaveTitle();
        if (_live.IsRunning)
        {
            _live.Cancel();
            return;
        }
        var snapshot = new ProjectionSnapshot(TitleInput.Text, Written, _settings.MarkdownEnabled.Value);
        if (Organizes && !_quota.IsShort && snapshot.Content.Trim().Length > 0)
        {
            if (ImageMarkers.Count(snapshot.Content) > ImageMarkers.Most)
            {
                Hinted?.Invoke("图片太多", ImageMarkers.TooMany, 5);
                return;
            }
            var running = _live.Run(snapshot.Content);
            Refresh();
            var conversion = await running;
            ContentInput.Text = conversion?.Text ?? snapshot.Content;
            if (_disposed) return;
            if (conversion is not null) _quota.Learn(conversion);
            Refresh();
            if (conversion?.Problem is { } problem)
            {
                ConversionFailed?.Invoke(problem);
                return;
            }
            snapshot = snapshot with { Content = conversion?.Text ?? snapshot.Content }; // 取消了就照原文投送
        }
        Submitted?.Invoke(snapshot);
    }
}
