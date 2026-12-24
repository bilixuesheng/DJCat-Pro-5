using DJCat.Core.Home;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Store;

/// <summary>列表空着时说明为什么、可以做什么。</summary>
public sealed partial class EmptyCard : UserControl
{
    private Action? _action;

    public EmptyCard()
    {
        InitializeComponent();
        Icon.Glyph = IconLibrary.Glyph("APPLICATION");
        ActionButton.Click += (_, _) => _action?.Invoke();
    }

    /// <param name="button">空的就没有按钮。</param>
    internal void Show(string title, string text, string button = "", Action? action = null)
    {
        (TitleText.Text, ContentText.Text, ActionButton.Content, _action) = (title, text, button, action);
        ActionButton.Visibility = button.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Visibility = Visibility.Visible;
    }
}
