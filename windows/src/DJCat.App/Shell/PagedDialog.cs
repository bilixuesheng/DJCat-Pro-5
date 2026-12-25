using DJCat.Core.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace DJCat.App.Shell;

/// <summary>对话框里的一页。</summary>
/// <param name="View">自己管滚动。</param>
/// <param name="Accept">主按钮的字。</param>
/// <param name="Commit">点了主按钮；返回不能接受的原因，null 是接受。</param>
internal sealed record DialogPage(string Title, FrameworkElement View, string Accept, Func<Task<string?>> Commit);

/// <summary>可以一层层往里走的对话框：WinUI 一次只许开一个对话框，要再选点什么就在里面换一页，确定或取消都回到上一页。</summary>
internal sealed partial class PagedDialog : AppDialog
{
    private readonly Stack<DialogPage> _pages = [];
    private readonly InfoBar _problem = new() { Severity = InfoBarSeverity.Error, IsOpen = false };
    private readonly ContentPresenter _host = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };

    private bool _isAccepted;

    private PagedDialog(FrameworkElement owner) : base(owner)
    {
        var root = owner.XamlRoot;
        Resources["ContentDialogMaxWidth"] = 720d;
        DefaultButton = ContentDialogButton.Primary;
        CloseButtonText = "取消";
        Content = new StackPanel { Spacing = 8, Children = { _problem, _host } };
        PrimaryButtonClick += OnAccept;
        CloseButtonClick += (_, e) => e.Cancel = Back();
        Fit();
        root.Changed += OnRootChanged;
        Opened += (_, _) => Fit();
        Closed += (_, _) => root.Changed -= OnRootChanged;
    }

    /// <summary>从 <paramref name="page"/> 开始，返回它有没有被接受。</summary>
    /// <param name="page">拿到对话框以便往里走。</param>
    public static async Task<bool> Show(FrameworkElement owner, Func<PagedDialog, DialogPage> page)
    {
        var dialog = new PagedDialog(owner);
        dialog.Push(page(dialog));
        return await dialog.ShowAsync() == ContentDialogResult.Primary || dialog._isAccepted;
    }

    /// <summary>和点了主按钮一样：在列表里双击。</summary>
    public async void Accept()
    {
        if (!await Commit()) return;
        _isAccepted = true;
        Hide();
    }

    public void Push(DialogPage page)
    {
        _pages.Push(page);
        Turn();
        if (_pages.Count > 1) Focus(() => FocusManager.FindFirstFocusableElement(page.View) as Control);
    }

    private bool Back()
    {
        if (_pages.Count == 1) return false;
        _pages.Pop();
        Turn();
        Focus(() => GetTemplateChild("PrimaryButton") as Control); // 不放到页面里，免得滚走
        return true;
    }

    /// <summary>换掉的那一页带走了键盘焦点；没有焦点，打字和 Esc 都不灵。等菜单收起来再放，它收起时会把焦点还给已经不在的按钮。</summary>
    private void Focus(Func<Control?> target) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => target()?.Focus(FocusState.Programmatic));

    private void Turn()
    {
        var page = _pages.Peek();
        (Title, PrimaryButtonText, _host.Content, _problem.IsOpen) = (page.Title, page.Accept, page.View, false);
        Fit();
    }

    private async void OnAccept(ContentDialog sender, ContentDialogButtonClickEventArgs e)
    {
        var deferral = e.GetDeferral();
        e.Cancel = !await Commit();
        deferral.Complete();
    }

    /// <returns>最外面那一页也接受了，该关了。</returns>
    private async Task<bool> Commit()
    {
        try
        {
            if (await _pages.Peek().Commit() is not { } problem) return !Back();
            Tell(problem);
        }
        catch (Exception error)
        {
            Log.Error($"对话框“{Title}”出错", error);
            Tell(error.Reason());
        }
        return false;
    }

    private void Tell(string problem)
    {
        (_problem.Message, _problem.IsOpen) = (problem, true);
        Fit();
    }

    private void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => Fit();

    /// <summary>标题、出错提示和按钮之外都给内容；窗口小就跟着小。</summary>
    private void Fit()
    {
        (_host.Width, _host.Height) = (Math.Clamp(XamlRoot.Size.Width - 120, 240, 600), Math.Clamp(XamlRoot.Size.Height - 208, 120, 520));
        if (GetTemplateChild("ContentScrollViewer") is not ScrollViewer outer) return;
        UpdateLayout();
        _host.Height = Math.Max(120, _host.Height - outer.ScrollableHeight); // 对话框自己也能滚一点的话，页面就滚不顺了
    }
}
