using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DJCat.App.Shell;

internal static class Dialogs
{
    /// <summary>已经有对话框开着：WinUI 一次只许开一个。</summary>
    public static bool IsOpen(XamlRoot root) => VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Any(p => p.Child is ContentDialog);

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

    private static ContentDialog Make(FrameworkElement owner, string title, string text) => new AppDialog(owner) { Title = title, Content = text };
}

/// <summary>跟着软件的主题和 App Font 走的对话框：系统的模板把字体写死了。</summary>
public partial class AppDialog : ContentDialog
{
    public AppDialog(FrameworkElement owner)
    {
        (XamlRoot, RequestedTheme, Language) = (owner.XamlRoot, owner.ActualTheme, Theme.Language);
        Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"]; // 派生类没有自己的默认样式
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        var font = App.Services.Theme.Font;
        if (GetTemplateChild("Title") is Control title) title.FontFamily = font;
        if (GetTemplateChild("Content") is ContentPresenter content) content.FontFamily = font;
    }
}
