using DJCat.Core.Diagnostics;
using DJCat.Core.Storage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Shell;

/// <summary>搬数据时盖在主窗口上的进度，能取消。这时程序别的部分都停了，完了只能重新打开。</summary>
internal static class MovingDialog
{
    /// <returns>原来的数据现在放在哪里；没搬成是 null，数据仍在原来的位置。</returns>
    public static async Task<string?> Run(MainWindow window, StorageSwitch storage)
    {
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var bar = new ProgressBar { Maximum = Math.Max(1, storage.Size) };
        AutomationProperties.SetName(bar, "复制进度");
        var dialog = new AppDialog((FrameworkElement)window.Content) { Title = $"正在切换到{storage.Modes.Other}", Content = new StackPanel { Width = 400, Spacing = 16, Children = { text, bar } }, PrimaryButtonText = "取消" };
        using var cancel = new CancellationTokenSource();
        var isOver = false;
        dialog.PrimaryButtonClick += (_, _) =>
        {
            if (isOver) return;
            dialog.IsPrimaryButtonEnabled = false;
            text.Text = "正在取消…";
            cancel.Cancel();
        };
        dialog.Closing += (_, e) => e.Cancel = !isOver; // 停下来才关

        var copied = 0L;
        var timer = new Ticker(Refresh, repeats: true);
        Refresh();
        timer.Start(TimeSpan.FromMilliseconds(100));
        var closed = dialog.ShowAsync();
        try { return await Task.Run(() => StorageMigration.Run(storage.Folder, storage.Target, done => Volatile.Write(ref copied, done), cancel.Token)); }
        catch (OperationCanceledException) { return null; }
        catch (Exception e)
        {
            _ = Program.Errors!.Report(e);
            isOver = true;
            (dialog.Title, bar.Visibility, text.Text) = ($"没能切换到{storage.Modes.Other}", Visibility.Collapsed, $"数据仍在原来的位置。\n\n{e.Reason()}");
            (dialog.PrimaryButtonText, dialog.IsPrimaryButtonEnabled) = ("重新打开电教猫", true);
            await closed;
            return null;
        }
        finally { timer.Stop(); }

        void Refresh()
        {
            if (isOver || cancel.IsCancellationRequested) return;
            var done = Math.Min(Volatile.Read(ref copied), storage.Size);
            (bar.Value, text.Text) = (done, $"已复制 {AppCache.Describe(done)} / {AppCache.Describe(storage.Size)}。完成后电教猫会自动重新打开。");
        }
    }
}
