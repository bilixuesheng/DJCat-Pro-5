using DJCat.App.Shell;
using DJCat.Core.AI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Projection;

/// <summary>「AI 整理 Markdown」：看着 AI 一段段写出来，满意了才换进正文。</summary>
public sealed partial class ConversionDialog : ContentDialog
{
    private readonly LiveConversion _live;
    private readonly QuotaWatch _quota;
    private string? _result;

    private ConversionDialog(FrameworkElement owner, string text)
    {
        InitializeComponent();
        Dialogs.Bold(Problem);
        (XamlRoot, RequestedTheme) = (owner.XamlRoot, owner.ActualTheme);
        _live = new(Input, Glow);
        _quota = new(() => _result is null, Refresh);
        Input.Text = text;
        Fit();
        XamlRoot.Changed += OnRootChanged;
        Closed += (_, _) => XamlRoot.Changed -= OnRootChanged;
        _quota.Start();
        Refresh();
    }

    /// <summary>从 <paramref name="text"/> 开始，返回整理好的正文；没用结果是 null。</summary>
    internal static async Task<string?> Show(FrameworkElement owner, string text)
    {
        var dialog = new ConversionDialog(owner, text);
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? dialog._result : null;
    }

    private async void OnPrimary(ContentDialog sender, ContentDialogButtonClickEventArgs e)
    {
        if (_result is not null) return; // 「使用结果」
        e.Cancel = true;
        var text = Input.Text.ReplaceLineEndings("\n").Trim();
        if (ImageMarkers.Count(text) > ImageMarkers.Most)
        {
            Tell("图片太多", ImageMarkers.TooMany);
            return;
        }
        Problem.IsOpen = false;
        (IsPrimaryButtonEnabled, CloseButtonText) = (false, "取消整理");
        if (await _live.Run(text) is not { } conversion) return; // 取消就是连对话框一起关掉
        CloseButtonText = "取消";
        if (conversion.Text is { } result)
        {
            _quota.Learn(conversion);
            (Input.Text, Input.IsReadOnly, _result) = (result, true, result);
            (IsPrimaryButtonEnabled, PrimaryButtonText) = (true, "使用结果");
            (GetTemplateChild("PrimaryButton") as Button)?.Focus(FocusState.Programmatic); // 刚才按不动时焦点让给了「取消」，回车和高亮都跟着焦点走
        }
        else
        {
            Input.Text = text;
            Tell("整理失败", conversion.Problem!);
            _quota.Ask(); // 扣没扣点以服务端为准
        }
    }

    private void Tell(string title, string text) => (Problem.Title, Problem.Message, Problem.IsOpen) = (title, text, true);

    private void OnClosing(ContentDialog sender, ContentDialogClosingEventArgs e)
    {
        if (e.Cancel) return;
        _quota.Stop();
        _live.Cancel();
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        var quota = _quota.Quota;
        QuotaText.Text = string.Join("　·　", new[]
        {
            $"剩余 {_quota.Remaining}/{quota?.Limit ?? Quota.DefaultLimit}", $"当前每次扣 {quota?.Cost ?? 1} 点",
            quota is { HasPeak: true } ? $"双倍时段：{Quota.PeakHours}" : null, "每天 0 点刷新", "禁止滥用", "设置中可自定义风格",
        }.OfType<string>());
        if (!_live.IsRunning && _result is null) IsPrimaryButtonEnabled = quota is { IsEnough: true } && !string.IsNullOrWhiteSpace(Input.Text);
    }

    private void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => Fit();

    /// <summary>标题和按钮之外都给内容；窗口小就跟着小，字多就在输入框里滚。</summary>
    private void Fit() => (Layout.Width, Layout.Height) = (Math.Clamp(XamlRoot.Size.Width - 120, 240, 632), Math.Clamp(XamlRoot.Size.Height - 220, 160, 420));
}
