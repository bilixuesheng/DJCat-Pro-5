using DJCat.App.Markdown;
using DJCat.App.Shell;
using DJCat.Core.Storage;
using DJCat.Core.Update;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Preferences;

/// <summary>「关于」最上面的一张：现在是哪一版、有没有新的、更新了什么，下载和安装也在这里。状态都在 <see cref="UpdateSession"/>，页面换了照样在下。</summary>
internal static class UpdateCard
{
    public static SettingItem For(Services services) => SettingItem.Drawn("检查更新", bindings => Build(services.Updates, services.Folder.Root, bindings));

    private static StackPanel Build(UpdateSession updates, string root, Bindings bindings)
    {
        var button = new Button();
        var card = new SettingCard("INFO", Program.Name, "", button);
        var bar = new ProgressBar { Margin = new(48, 0, 16, 16) };
        AutomationProperties.SetName(bar, "更新进度");
        var notes = new StackPanel { Margin = new(48, 0, 16, 16), Spacing = 4, Visibility = Visibility.Collapsed }; // 空着也会占它的外边距
        var pictures = new Pictures(root);
        Release? written = null;

        button.Click += (_, _) => _ = updates.Step switch
        {
            UpdateStep.Available => updates.Download(),
            UpdateStep.Ready => updates.Install(),
            UpdateStep.Downloading or UpdateStep.Unpacking => Cancel(),
            _ => updates.Check(),
        };
        updates.Changed += Refresh;
        bindings.OnDispose(() =>
        {
            updates.Changed -= Refresh;
            pictures.Dispose();
        });
        bindings.Shown += Refresh; // 「今天」过了零点就不是今天了
        Refresh();
        return new() { Children = { card, bar, notes } };

        Task Cancel()
        {
            updates.Cancel();
            return Task.CompletedTask;
        }

        void Refresh()
        {
            var (step, version, progress) = (updates.Step, updates.Release?.Version, updates.Progress);
            card.Label(Program.Name, step switch
            {
                UpdateStep.Checking => $"版本 {Program.Version} · 正在检查更新…",
                UpdateStep.Available when updates.Problem.Length > 0 => $"{version} 没能下载：{updates.Problem}",
                UpdateStep.Available => $"版本 {Program.Version}，可以更新到 {version}",
                UpdateStep.Downloading when updates.Retrying > 0 => $"连接断开了，正在第 {updates.Retrying} 次重试…",
                UpdateStep.Downloading => $"正在下载 {version}" + (progress.Received == 0 ? "…" : progress.Total > 0 ? $"，{Amount(progress.Received)} / {Amount(progress.Total)}" : $"，{Amount(progress.Received)}"),
                UpdateStep.Unpacking => $"正在准备 {version}…",
                UpdateStep.Ready when updates.Problem.Length > 0 => $"没能开始更新：{updates.Problem}",
                UpdateStep.Ready => $"{version} 已准备好，更新时会重启电教猫",
                UpdateStep.Installing => $"正在更新到 {version}，电教猫马上会重启",
                _ when updates.Problem.Length > 0 => $"版本 {Program.Version} · 没能检查更新：{updates.Problem}",
                _ when updates.CheckedAt is { } at => $"版本 {Program.Version} · 已是最新，{(at.LocalDateTime.Date == DateTime.Today ? "今天" : $"{at:M 月 d 日}")} {at:HH:mm} 检查过",
                _ => $"版本 {Program.Version}",
            });
            button.Content = step switch
            {
                UpdateStep.Available => updates.Problem.Length > 0 ? "重试" : "下载更新",
                UpdateStep.Downloading or UpdateStep.Unpacking => "取消",
                UpdateStep.Ready or UpdateStep.Installing => "立即更新",
                _ => "检查更新",
            };
            button.IsEnabled = step is not (UpdateStep.Checking or UpdateStep.Installing);
            button.Style = (Style)Application.Current.Resources[step is UpdateStep.Available or UpdateStep.Ready or UpdateStep.Installing ? "AccentButtonStyle" : "DefaultButtonStyle"];

            var (working, percent) = step switch
            {
                UpdateStep.Downloading => (true, progress.Total > 0 ? 100.0 * progress.Received / progress.Total : 0),
                UpdateStep.Unpacking => (true, updates.Unpacked),
                UpdateStep.Checking or UpdateStep.Installing => (true, 0),
                _ => (false, 0),
            };
            bar.Visibility = working ? Visibility.Visible : Visibility.Collapsed;
            (bar.IsIndeterminate, bar.Value) = (working && percent == 0, percent);

            if (written == updates.Release) return;
            written = updates.Release;
            notes.Children.Clear();
            notes.Visibility = written is { Notes.Length: > 0 } ? Visibility.Visible : Visibility.Collapsed;
            if (written is not { Notes.Length: > 0 }) return;
            notes.Children.Add(new TextBlock { Text = $"{version} 更新了什么", Style = (Style)Application.Current.Resources["BodyStrongTextStyle"] });
            notes.Children.Add(new MarkdownView(written.Notes, pictures));
        }
    }

    private static string Amount(long bytes) => AppCache.Describe(bytes);
}
