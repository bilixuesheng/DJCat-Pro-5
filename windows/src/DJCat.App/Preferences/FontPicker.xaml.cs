using DJCat.App.Shell;
using DJCat.Core.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace DJCat.App.Preferences;

/// <summary>选字体：搜索、每行用字体自己写名字，下面一行示例文字。</summary>
public sealed partial class FontPicker : UserControl
{
    private readonly PagedDialog _dialog;
    private readonly AppFont _font;
    private readonly FontSlot _slot;
    private IReadOnlyList<FontChoice> _all = [];
    private string _chosen;

    private FontPicker(PagedDialog dialog, AppFont font, FontSlot slot)
    {
        InitializeComponent();
        (_dialog, _font, _slot, _chosen) = (dialog, font, slot, font.Setting(slot).Value);
        ShowSample();
        Read();
    }

    internal static Task<bool> Show(FrameworkElement owner, string title, AppFont font, FontSlot slot) => PagedDialog.Show(owner, dialog =>
    {
        var picker = new FontPicker(dialog, font, slot);
        return new(title, picker, "选择", () =>
        {
            font.Setting(slot).Value = picker._chosen;
            return Task.FromResult<string?>(null);
        });
    });

    /// <summary>列表里那一行的字体。</summary>
    public static FontFamily Family(string families) => new(families);

    private async void Read()
    {
        Reading.IsActive = true;
        _all = await Task.Run(() => _font.Choices(_slot));
        Reading.IsActive = false;
        Filter();
    }

    private void OnSearch(object sender, TextChangedEventArgs e) => Filter();

    private void Filter()
    {
        var found = _all.Where(c => c.Text.Contains(SearchBox.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToList();
        Choices.ItemsSource = found;
        NothingText.Visibility = found.Count == 0 && _all.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Choices.SelectedItem = found.Find(c => c.Value == _chosen);
        if (Choices.SelectedItem is { } item) Choices.ScrollIntoView(item);
    }

    private void OnChoice(object sender, SelectionChangedEventArgs e)
    {
        if (Choices.SelectedItem is not FontChoice choice) return;
        _chosen = choice.Value;
        ShowSample();
    }

    private void OnDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is FontChoice) _dialog.Accept();
    }

    private void ShowSample() => Sample.FontFamily = Family(_font.With(_slot, _chosen));
}
