using DJCat.App.Shell;
using DJCat.Core.Diagnostics;
using DJCat.Core.Home;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace DJCat.App.Home;

/// <summary>一个 Home Action 要填的几项。</summary>
internal sealed partial class ActionForm : UserControl
{
    /// <param name="accept">“添加”或者“保存”。</param>
    public ActionForm(HomeAction action, string accept, Action<HomeAction> saved)
    {
        var (view, read) = Build(action);
        view.Padding = new(0, 0, 16, 8);
        Content = new ScrollViewer { Content = view };
        Page = new(action.Label, this, accept, () =>
        {
            var edited = read(action);
            var problem = edited.Problem();
            if (problem is null) saved(edited);
            return Task.FromResult(problem);
        });
    }

    public DialogPage Page { get; }

    private (StackPanel, Func<HomeAction, HomeAction>) Build(HomeAction a)
    {
        var view = new StackPanel { Spacing = 12 };
        T Add<T>(T element) where T : UIElement
        {
            view.Children.Add(element);
            return element;
        }

        TextBox Line(string header, string text, string placeholder, params (string Button, Func<Task<string?>> Pick)[] buttons)
        {
            var box = new TextBox { Header = header, Text = text, PlaceholderText = placeholder };
            var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new() }, Children = { box } };
            foreach (var (name, pick) in buttons)
            {
                var button = new Button { Content = CardFace.Labeled("FOLDER", name), VerticalAlignment = VerticalAlignment.Bottom };
                AutomationProperties.SetName(button, name + header);
                button.Click += async (_, _) =>
                {
                    button.IsEnabled = false; // 选择窗口开着时不再开第二个
                    try { box.Text = await pick() ?? box.Text; }
                    catch (Exception e) { Log.Error("打不开选择窗口", e); }
                    finally { button.IsEnabled = true; }
                };
                Grid.SetColumn(button, row.ColumnDefinitions.Count);
                row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
                row.Children.Add(button);
            }
            Add(row);
            return box;
        }

        void Note(string text) => Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["CardCaptionStyle"] });

        switch (a.Kind)
        {
            case ActionKind.Program:
            {
                var target = Line("程序或命令", a.Target, "", ("选择", () => PickFile(".exe", ".com", ".bat", ".cmd")));
                var arguments = Line("参数", a.Arguments, "可选，例如 --profile default");
                var folder = Line("工作目录", a.WorkingDirectory, "可选，默认为程序所在的文件夹", ("选择", PickFolder));
                var wait = Add(new CheckBox { Content = "等待程序结束后继续", IsChecked = a.Wait });
                return (view, x => x with { Target = target.Text.Trim(), Arguments = arguments.Text.Trim(), WorkingDirectory = folder.Text.Trim(), Wait = wait.IsChecked == true });
            }
            case ActionKind.Shell:
            {
                var command = Add(new TextBox { Header = "命令", Text = a.Target.ReplaceLineEndings("\r"), PlaceholderText = "输入 Windows Shell 命令", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 140 });
                Note("Shell 命令会直接在本机执行，请确认内容可信。");
                var folder = Line("工作目录", a.WorkingDirectory, "可选", ("选择", PickFolder));
                var wait = Add(new CheckBox { Content = "等待命令结束后继续", IsChecked = a.Wait });
                var console = Add(new CheckBox { Content = "显示控制台窗口", IsChecked = a.ShowConsole });
                return (view, x => x with { Target = command.Text.ReplaceLineEndings("\n").Trim(), WorkingDirectory = folder.Text.Trim(), Wait = wait.IsChecked == true, ShowConsole = console.IsChecked == true });
            }
            case ActionKind.Url:
            {
                var address = Line("网页地址", a.Target, "例如 https://example.com");
                return (view, x => x with { Target = address.Text.Trim() });
            }
            case ActionKind.Path:
            {
                var path = Line("目标", a.Target, "", ("文件", () => PickFile("*")), ("文件夹", PickFolder));
                return (view, x => x with { Target = path.Text.Trim() });
            }
            case ActionKind.Wallpaper:
            {
                var picture = Line("图片", a.Target, "JPG、PNG 或 BMP 图片", ("选择", () => PickFile(HomeAction.WallpaperTypes)));
                Note("换成这一张固定的图，所有屏幕同一张。");
                return (view, x => x with { Target = picture.Text.Trim() });
            }
            default:
            {
                var seconds = Add(new NumberBox { Header = "等待时间（秒）", Value = a.Seconds, Minimum = 1, Maximum = HomeAction.LongestDelay, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline, SmallChange = 1, LargeChange = 10 });
                return (view, x => x with { Seconds = double.IsNaN(seconds.Value) ? 1 : (int)seconds.Value });
            }
        }
    }

    private async Task<string?> PickFile(params string[] types)
    {
        var picker = new FileOpenPicker(XamlRoot.ContentIslandEnvironment.AppWindowId);
        foreach (var type in types) picker.FileTypeFilter.Add(type);
        return (await picker.PickSingleFileAsync())?.Path;
    }

    private async Task<string?> PickFolder() => (await new FolderPicker(XamlRoot.ContentIslandEnvironment.AppWindowId).PickSingleFolderAsync())?.Path;
}
