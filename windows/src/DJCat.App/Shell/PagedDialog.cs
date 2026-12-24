using DJCat.Core.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Shell;

/// <summary>对话框里的一页。</summary>
/// <param name="View">自己管滚动。</param>
/// <param name="Accept">主按钮的字。</param>
/// <param name="Commit">点了主按钮；返回不能接受的原因，null 是接受。</param>
internal sealed record DialogPage(string Title, FrameworkElement View, string Accept, Func<Task<string?>> Commit);

/// <summary>可以一层层往里走的对话框：WinUI 一次只许开一个对话框，要再选点什么就在里面换一页，确定或取消都回到上一页。</summary>
internal sealed partial class PagedDialog : ContentDialog
{
    private readonly Stack<DialogPage> _pages = [];
    private readonly InfoBar _problem = new() { Severity = InfoBarSeverity.Error, IsOpen = false };
    private readonly ContentPresenter _host = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };

    private PagedDialog(XamlRoot root)
    {
        XamlRoot = root;
        Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"];
        Resources["ContentDialogMaxWidth"] = 720d;
        DefaultButton = ContentDialogButton.Primary;
        CloseButtonText = "取消";
        Content = new StackPanel { Spacing = 8, Children = { _problem, _host } };
        PrimaryButtonClick += OnAccept;
        CloseButtonClick += (_, e) => e.Cancel = Back();
        Fit();
        root.Changed += OnRootChanged;
        Closed += (_, _) => root.Changed -= OnRootChanged;
    }

    /// <summary>从 <paramref name="page"/> 开始，返回它有没有被接受。</summary>
    /// <param name="page">拿到对话框以便往里走。</param>
    public static async Task<bool> Show(FrameworkElement owner, Func<PagedDialog, DialogPage> page)
    {
        var dialog = new PagedDialog(owner.XamlRoot) { RequestedTheme = owner.ActualTheme };
        dialog.Push(page(dialog));
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    public void Push(DialogPage page)
    {
        _pages.Push(page);
        Turn();
    }

    private bool Back()
    {
        if (_pages.Count == 1) return false;
        _pages.Pop();
        Turn();
        return true;
    }

    private void Turn()
    {
        var page = _pages.Peek();
        (Title, PrimaryButtonText, _host.Content, _problem.IsOpen) = (page.Title, page.Accept, page.View, false);
    }

    private async void OnAccept(ContentDialog sender, ContentDialogButtonClickEventArgs e)
    {
        var deferral = e.GetDeferral();
        e.Cancel = true;
        try
        {
            if (await _pages.Peek().Commit() is { } problem) (_problem.Message, _problem.IsOpen) = (problem, true);
            else e.Cancel = Back();
        }
        catch (Exception error)
        {
            Log.Error($"对话框“{Title}”出错", error);
            (_problem.Message, _problem.IsOpen) = (error.Reason(), true);
        }
        deferral.Complete();
    }

    private void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => Fit();

    /// <summary>标题和按钮之外都给内容；窗口小就跟着小。</summary>
    private void Fit() => (_host.Width, _host.Height) = (Math.Clamp(XamlRoot.Size.Width - 120, 240, 600), Math.Clamp(XamlRoot.Size.Height - 196, 120, 520));
}
