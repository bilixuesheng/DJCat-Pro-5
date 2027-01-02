using DJCat.App.Markdown;
using DJCat.App.Shell;
using DJCat.Core.Update;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Preferences;

/// <summary>单独弹出来的更新日志，更新卡片和右下角的提示都开它。</summary>
internal static class UpdateNotes
{
    /// <summary>更新接口没给日志时不出现按钮，和 Pro 5 一样。</summary>
    public static bool Has(Release? release) => release is { Notes.Length: > 0 };

    /// <returns>看完要下载。</returns>
    public static async Task<bool> Show(FrameworkElement owner, Services services)
    {
        var updates = services.Updates;
        if (updates.Release is not { } release || Dialogs.IsOpen(owner.XamlRoot)) return false;
        using var pictures = new Pictures(services.Folder.Root);
        var dialog = new AppDialog(owner)
        {
            Title = $"发现新版本: v{release.Version}",
            Content = new ScrollViewer { Padding = new(0, 0, 16, 0), Content = new MarkdownView(release.Notes, pictures) }, // 自己滚，标题留在原处
            CloseButtonText = "关闭",
        };
        if (updates.Step == UpdateStep.Available) (dialog.PrimaryButtonText, dialog.CloseButtonText, dialog.DefaultButton) = ("下载更新", "暂不更新", ContentDialogButton.Primary);
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }
}
