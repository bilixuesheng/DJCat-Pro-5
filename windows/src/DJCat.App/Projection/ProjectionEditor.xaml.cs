using DJCat.Core.Home;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Projection;

/// <summary>写要投送的标题和正文。</summary>
public sealed partial class ProjectionEditor : UserControl
{
    internal ProjectionEditor(string title)
    {
        InitializeComponent();
        BackIcon.Glyph = IconLibrary.Glyph("RETURN");
        TitleInput.Text = title;
    }

    /// <summary>点了「投送」：标题和正文。</summary>
    internal event Action<string, string>? Submitted;

    /// <summary>点了「返回」。</summary>
    internal event Action? Left;

    internal void ClearContent() => ContentInput.Text = "";

    private void OnBack(object sender, RoutedEventArgs e) => Left?.Invoke();

    private void OnProject(object sender, RoutedEventArgs e) => Submitted?.Invoke(TitleInput.Text, ContentInput.Text.ReplaceLineEndings("\n"));
}
