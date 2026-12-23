using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Shell;

internal static class Dialogs
{
    /// <summary>问一句，返回是不是点了 <paramref name="yes"/>。</summary>
    public static async Task<bool> Ask(FrameworkElement owner, string title, string text, string yes) => await new ContentDialog
    {
        XamlRoot = owner.XamlRoot, RequestedTheme = owner.ActualTheme, Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"],
        Title = title, Content = text, PrimaryButtonText = yes, CloseButtonText = "取消", DefaultButton = ContentDialogButton.Primary,
    }.ShowAsync() == ContentDialogResult.Primary;
}
