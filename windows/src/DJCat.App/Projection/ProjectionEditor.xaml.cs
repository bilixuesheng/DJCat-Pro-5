using DJCat.Core.Home;
using DJCat.Core.Projection;
using DJCat.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Projection;

/// <summary>写要投送的标题和正文。标题记在设置里，下次还在；正文投送完就清空，要找回来用「导入」。</summary>
public sealed partial class ProjectionEditor : UserControl
{
    private readonly ProjectionSettings _settings;

    internal ProjectionEditor(ProjectionSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        (BackIcon.Glyph, ImportIcon.Glyph, ProjectIcon.Glyph) = (IconLibrary.Glyph("RETURN"), IconLibrary.Glyph("DOCUMENT"), IconLibrary.Glyph("SEND"));
        TitleInput.Text = settings.Title.Value;
        settings.MarkdownEnabled.Follow(on =>
        {
            MarkdownBox.IsChecked = on;
            ContentInput.PlaceholderText = on ? "支持 Markdown 语法" : "在此输入要投送的正文";
        });
        MarkdownBox.Click += (_, _) => settings.MarkdownEnabled.Value = MarkdownBox.IsChecked is true;
    }

    /// <summary>点了「投送」。</summary>
    internal event Action<ProjectionSnapshot>? Submitted;

    /// <summary>点了「返回」。</summary>
    internal event Action? Left;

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
            var ask = new ContentDialog
            {
                XamlRoot = XamlRoot, RequestedTheme = ActualTheme, Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"],
                Title = "未投送内容", Content = "您还有内容未投送，是否退出？", PrimaryButtonText = "退出", CloseButtonText = "取消", DefaultButton = ContentDialogButton.Close,
            };
            if (await ask.ShowAsync() != ContentDialogResult.Primary) return;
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

    private void OnProject(object sender, RoutedEventArgs e)
    {
        SaveTitle();
        Submitted?.Invoke(new(TitleInput.Text, Written, _settings.MarkdownEnabled.Value));
    }
}
