using DJCat.Core.AppStore;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Shell;

/// <summary>Relocation Toast：搬动时没有 ×，成功后五秒收起，失败时留着等人关。不给「重试」：重试要重新确认强制关闭程序，回设置里再来一次。</summary>
internal sealed class RelocationToast
{
    private readonly ProgressBar _progress = new() { Margin = new(0, 4, 0, 12) };

    public RelocationToast()
    {
        // 不从 InfoBar 派生：只写在代码里的派生类，WinUI 认不出它是 InfoBar，套样式时报错。
        Bar = Dialogs.Bold(new() { MinWidth = 360, IsClosable = false, IsOpen = true, Content = _progress });
        AutomationProperties.SetName(_progress, "迁移进度");
    }

    public InfoBar Bar { get; }

    public void Show(RelocationNotice notice)
    {
        (Bar.Title, Bar.Message) = (notice.Title, notice.Text);
        Bar.Severity = notice.Step switch { RelocationStep.Succeeded => InfoBarSeverity.Success, RelocationStep.Failed => InfoBarSeverity.Error, _ => InfoBarSeverity.Informational };
        (_progress.IsIndeterminate, _progress.Value) = (notice.Percent is null, notice.Percent ?? 0);
        if (notice.Step == RelocationStep.Moving) return;
        Bar.Content = null;
        Bar.IsClosable = true;
        if (notice.Step == RelocationStep.Succeeded) Ticker.After(TimeSpan.FromSeconds(5), () => Bar.IsOpen = false);
    }
}
