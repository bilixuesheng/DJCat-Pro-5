using DJCat.App.Preferences;
using DJCat.App.Shell;
using DJCat.Core.Home;
using DJCat.Core.Markdown;
using DJCat.Core.Projection;
using DJCat.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace DJCat.App.Projection;

/// <summary>写要投送的标题和正文。标题记在设置里，下次还在；正文投送完就清空，要找回来用「导入」。</summary>
public sealed partial class ProjectionEditor : UserControl, IReleasable
{
    private readonly Bindings _bindings = new();
    private readonly ProjectionSettings _settings;
    private readonly ContentPaster _paster;

    internal ProjectionEditor(ProjectionSettings settings, PastedImages images)
    {
        InitializeComponent();
        _settings = settings;
        (BackIcon.Glyph, ImportIcon.Glyph, PasteIcon.Glyph, PictureIcon.Glyph, ProjectIcon.Glyph) = (IconLibrary.Glyph("RETURN"), IconLibrary.Glyph("DOCUMENT"), IconLibrary.Glyph("PASTE"), IconLibrary.Glyph("PHOTO"), IconLibrary.Glyph("SEND"));
        TitleInput.Text = settings.Title.Value;
        _bindings.Follow(settings.MarkdownEnabled, on =>
        {
            MarkdownBox.IsChecked = on;
            PictureButton.IsEnabled = on;
            ContentInput.PlaceholderText = on ? "支持 Markdown 语法" : "在此输入要投送的正文";
        });
        MarkdownBox.Click += (_, _) => settings.MarkdownEnabled.Value = MarkdownBox.IsChecked is true;
        _paster = new(ContentInput, DropArea, images, () => settings.MarkdownEnabled.Value, hint => Hinted?.Invoke(hint));
    }

    /// <summary>没有写了还没投送的正文；标题存在设置里。</summary>
    bool IReleasable.CanRelease => Written.Trim().Length == 0;

    public void Dispose()
    {
        SaveTitle();
        _bindings.Dispose();
    }

    /// <summary>点了「投送」。</summary>
    internal event Action<ProjectionSnapshot>? Submitted;

    /// <summary>点了「返回」。</summary>
    internal event Action? Left;

    /// <summary>贴不了，要告诉用户为什么。</summary>
    internal event Action<string>? Hinted;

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

    private async void OnBack(object sender, RoutedEventArgs e)
    {
        if (Written.Trim().Length > 0)
        {
            if (!await Dialogs.Ask(this, "未投送内容", "您还有内容未投送，是否退出？", "退出")) return;
        }
        SaveTitle();
        ClearContent();
        Left?.Invoke();
    }

    private void OnImportOpening(object sender, object e)
    {
        ImportMenu.Items.Clear();
        foreach (var template in ProjectionTemplate.All) Add(template.Name, "DOCUMENT", template.Fill(_settings.MarkdownEnabled.Value));
        Add("上次投送内容", "HISTORY", new ProjectionRecord(_settings).Last);

        void Add(string text, string icon, ProjectionSnapshot? snapshot)
        {
            var item = new MenuFlyoutItem { Text = text, IsEnabled = snapshot is not null, Icon = new FontIcon { Style = (Style)Application.Current.Resources["LibraryIconStyle"], Glyph = IconLibrary.Glyph(icon) } };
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

    private void OnProject(object sender, RoutedEventArgs e)
    {
        SaveTitle();
        Submitted?.Invoke(new(TitleInput.Text, Written, _settings.MarkdownEnabled.Value));
    }
}
