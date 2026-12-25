using System.Runtime.InteropServices.WindowsRuntime;
using DJCat.App.Shell;
using DJCat.Core.Diagnostics;
using DJCat.Core.Home;
using DJCat.Platform;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Windows.Storage.Pickers;

namespace DJCat.App.Home;

/// <summary>可选的一个图标：图标库里的，或从文件里读出来的一张图。</summary>
public sealed class IconChoice
{
    internal IconChoice(string name) => (Name, Glyph) = (name, IconLibrary.Glyph(name));

    internal IconChoice(string name, IconImage image)
    {
        (Name, Image) = (name, image);
        var bitmap = new WriteableBitmap(image.Width, image.Height);
        image.Pixels.CopyTo(bitmap.PixelBuffer);
        Picture = bitmap;
    }

    public string Name { get; }
    public string Glyph { get; } = "";
    public FontFamily Font => CardFace.FontOf(Name);
    public ImageSource? Picture { get; }
    internal IconImage? Image { get; }
}

/// <summary>选图标：图标库、图片文件，或者 ICO / EXE / DLL 里带的。</summary>
public sealed partial class IconPicker : UserControl
{
    private static readonly string[] Pictures = [".png", ".jpg", ".jpeg", ".bmp", ".webp"], IconFiles = [".ico", ".exe", ".dll"];
    private readonly List<IconChoice> _library = [.. IconLibrary.Names.Select(n => new IconChoice(n))];
    private IconChoice _chosen;

    internal IconPicker(string current, Action<IconChoice> picked)
    {
        InitializeComponent();
        BrowseButton.Content = CardFace.Labeled("FOLDER", "选择文件");
        _chosen = _library.First(c => c.Glyph == IconLibrary.Glyph(current)); // 几个名字是同一个字形时只列了一个
        SourceBox.SelectedIndex = 0;
        Page = new("选择图标", this, "选择", () =>
        {
            picked(_chosen);
            return Task.FromResult<string?>(null);
        });
    }

    internal DialogPage Page { get; }

    private bool FromLibrary => SourceBox.SelectedIndex == 0;

    private void OnSource(object sender, SelectionChangedEventArgs e)
    {
        SearchBox.Visibility = FromLibrary ? Visibility.Visible : Visibility.Collapsed;
        BrowseButton.Visibility = PreviewCard.Visibility = FromLibrary ? Visibility.Collapsed : Visibility.Visible; // 图标库里选中的那个已经描了边
        if (FromLibrary) Filter();
        else Choices.ItemsSource = null;
    }

    private void OnSearch(object sender, TextChangedEventArgs e) => Filter();

    private void Filter()
    {
        var found = _library.Where(c => c.Name.Contains(SearchBox.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        Choices.ItemsSource = found;
        Choices.SelectedItem = found.Find(c => c == _chosen);
        if (Choices.SelectedItem is { } item) Choices.ScrollIntoView(item);
        Preview();
    }

    private async void OnBrowse(object sender, RoutedEventArgs e)
    {
        BrowseButton.IsEnabled = false; // 选择窗口开着时不再开第二个
        try
        {
            var picker = new FileOpenPicker(XamlRoot.ContentIslandEnvironment.AppWindowId);
            foreach (var type in SourceBox.SelectedIndex == 1 ? Pictures : IconFiles) picker.FileTypeFilter.Add(type);
            if (await picker.PickSingleFileAsync() is not { } file) return;
            (Choices.ItemsSource, Reading.IsActive) = (null, true);
            var images = await Task.Run(() => IconImage.Read(file.Path));
            var choices = images.Select((image, i) => new IconChoice(images.Count == 1 ? Path.GetFileName(file.Path) : $"图标 {i + 1}", image)).ToList();
            Choices.ItemsSource = choices;
            Choices.SelectedItem = choices[0];
        }
        catch (Exception error)
        {
            Core.Diagnostics.Log.Warn("读不了选的图标", error);
            Choices.ItemsSource = null;
            PreviewName.Text = error.Reason();
        }
        finally
        {
            (Reading.IsActive, BrowseButton.IsEnabled) = (false, true);
        }
    }

    private void OnChoice(object sender, SelectionChangedEventArgs e)
    {
        if (Choices.SelectedItem is not IconChoice choice) return;
        _chosen = choice;
        Preview();
    }

    private void Preview() => (PreviewGlyph.Glyph, PreviewGlyph.FontFamily, PreviewImage.Source, PreviewName.Text) = (_chosen.Glyph, _chosen.Font, _chosen.Picture, _chosen.Name);
}
