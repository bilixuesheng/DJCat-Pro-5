using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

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

    /// <summary>通知的标题加粗：WinUI 写死成半粗，中文会退回常规（见 App.xaml）。</summary>
    public static InfoBar Bold(InfoBar bar)
    {
        bar.Loaded += (_, _) => Find(bar);
        return bar;

        static bool Find(DependencyObject at)
        {
            if (at is TextBlock { Name: "Title" } title)
            {
                title.FontWeight = FontWeights.Bold;
                return true;
            }
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
                if (Find(VisualTreeHelper.GetChild(at, i))) return true;
            return false;
        }
    }

    private static ContentDialog Make(FrameworkElement owner, string title, string text) => new AppDialog(owner) { Title = title, Content = text };
}

/// <summary>跟着软件的主题和 App Font 走的对话框：系统的模板把字体写死了。</summary>
internal partial class AppDialog : ContentDialog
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
        if (GetTemplateChild("Title") is Control title) (title.FontFamily, title.FontWeight) = (font, FontWeights.Bold); // 半粗的中文会退回常规，见 App.xaml
        if (GetTemplateChild("Content") is ContentPresenter content) content.FontFamily = font;
    }
}
