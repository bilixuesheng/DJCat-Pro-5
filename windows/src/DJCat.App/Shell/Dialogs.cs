using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Shell;

internal static class Dialogs
{
    /// <summary>问一句，返回是不是点了 <paramref name="yes"/>。</summary>
    public static async Task<bool> Ask(FrameworkElement owner, string title, string text, string yes)
    {
        var dialog = Make(owner, title, text);
        (dialog.PrimaryButtonText, dialog.CloseButtonText, dialog.DefaultButton) = (yes, "取消", ContentDialogButton.Primary);
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    /// <summary>说一件事，点「确定」关掉。</summary>
    public static async Task Tell(FrameworkElement owner, string title, string text)
    {
        var dialog = Make(owner, title, text);
        (dialog.CloseButtonText, dialog.DefaultButton) = ("确定", ContentDialogButton.Close);
        await dialog.ShowAsync();
    }

    private static ContentDialog Make(FrameworkElement owner, string title, string text) => new()
    {
        XamlRoot = owner.XamlRoot, RequestedTheme = owner.ActualTheme, Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"],
        Title = title, Content = text,
    };
}
