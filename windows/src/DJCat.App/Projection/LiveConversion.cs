using System.Text;
using DJCat.App.Shell;
using DJCat.Core.AI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DJCat.App.Projection;

/// <summary>在一个输入框里跑 AI 整理：框上亮起光带，AI 写一段就显示一段。编辑器和「AI 整理 Markdown」对话框共用。</summary>
internal sealed class LiveConversion
{
    private readonly TextBox _box;
    private readonly BusyGlow _glow;
    private readonly DispatcherQueueTimer _flush;
    private readonly StringBuilder _arrived = new(); // 还没写进输入框的
    private CancellationTokenSource? _cancel;

    /// <param name="glow">见 <see cref="BusyGlow"/>。</param>
    public LiveConversion(TextBox box, FrameworkElement glow)
    {
        (_box, _glow, _flush) = (box, new(glow), box.DispatcherQueue.CreateTimer());
        (_flush.Interval, _flush.IsRepeating) = (TimeSpan.FromMilliseconds(50), false); // 一个字一个字地写太费，攒一下
        _flush.Tick += (_, _) => Flush();
    }

    public bool IsRunning => _cancel is not null;

    /// <summary>
    /// 整理 <paramref name="text"/>，取消了是 null。期间输入框清空、不能改；结束时恢复可改，里面留着半成品（图片还是标记），由调用方换成该有的内容。
    /// </summary>
    public async Task<Conversion?> Run(string text)
    {
        using var cancel = _cancel = new();
        (_box.Text, _box.IsReadOnly) = ("", true);
        _glow.Start();
        try
        {
            return await App.Services.AI.Convert(text, piece =>
            {
                _arrived.Append(piece);
                if (!_flush.IsRunning) _flush.Start();
            }, cancel.Token);
        }
        catch (OperationCanceledException) { return null; }
        finally
        {
            _cancel = null;
            _flush.Stop();
            _arrived.Clear();
            _glow.Stop();
            _box.IsReadOnly = false;
        }
    }

    public void Cancel() => _cancel?.Cancel();

    private void Flush()
    {
        _box.IsReadOnly = false; // 只读时程序也插不进文字
        _box.Select(_box.Text.Length, 0);
        _box.SelectedText = _arrived.ToString();
        _box.Select(_box.Text.Length, 0);
        _box.IsReadOnly = true;
        _arrived.Clear();
        Scroller(_box)?.ChangeView(null, double.MaxValue, null, true);
    }

    private static ScrollViewer? Scroller(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child as ScrollViewer ?? Scroller(child)) is { } found) return found;
        }
        return null;
    }
}
