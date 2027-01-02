using DJCat.Core.Diagnostics;
using DJCat.Core.Markdown;
using DJCat.Core.Projection;
using DJCat.Platform;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI.Core;

namespace DJCat.App.Projection;

/// <summary>
/// 往正文里粘贴：「粘贴」按钮、快捷键、右键菜单、拖入和「插入图片」都从这里走，规则在 <see cref="Paste"/>。
/// 一次粘贴是一步撤销，网页图片后来换成短名字也算在这一步里。
/// </summary>
internal sealed class ContentPaster
{
    private readonly TextBox _box;
    private readonly PastedImages _images;
    private readonly Func<bool> _isMarkdown;
    private readonly Action<string> _hint;
    private readonly HashSet<string> _downloading = [];
    private (string Before, int Start, int Length, string Text, string After)? _last; // 最近一次粘贴

    /// <param name="hint">贴不了时告诉用户为什么。</param>
    public ContentPaster(TextBox box, UIElement dropArea, PastedImages images, Func<bool> isMarkdown, Action<string> hint)
    {
        (_box, _images, _isMarkdown, _hint) = (box, images, isMarkdown, hint);
        box.PreviewKeyDown += (_, e) => // 剪贴板里没有文字时输入框自己不理会 Ctrl+V，所以抢在它前面
        {
            if (!(e.Key == VirtualKey.V && IsDown(VirtualKey.Control) && !IsDown(VirtualKey.Menu) || e.Key == VirtualKey.Insert && IsDown(VirtualKey.Shift))) return;
            e.Handled = true;
            FromClipboard();
        };
        box.Paste += (_, e) => // 右键菜单里的「粘贴」
        {
            e.Handled = true;
            FromClipboard();
        };
        box.AllowDrop = false; // 它自己只收文字，图片和图文由外面这一层收
        dropArea.AllowDrop = true;
        dropArea.DragOver += (_, e) =>
        {
            if (!box.IsReadOnly && new[] { StandardDataFormats.StorageItems, StandardDataFormats.Html, StandardDataFormats.Text, StandardDataFormats.Bitmap }.Any(e.DataView.Contains)) e.AcceptedOperation = DataPackageOperation.Copy;
        };
        dropArea.Drop += OnDrop;

        static bool IsDown(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
    }

    public async void FromClipboard()
    {
        try
        {
            var data = Clipboard.GetContent();
            var pasted = Paste.From(await Read(data), _isMarkdown(), _images);
            if (pasted.Hint == Paste.Nothing) Log.Info($"剪贴板里没有能贴的，只有：{string.Join("、", data.AvailableFormats)}");
            Insert(pasted);
        }
        catch (Exception e) { Failed(e); } // 别的程序正占着剪贴板，或者给的内容读不出来
        _box.Focus(FocusState.Programmatic);
    }

    public void InsertPictures(IEnumerable<string> files) => Insert(Paste.Pictures(files, _images));

    private async void OnDrop(object sender, DragEventArgs e)
    {
        var at = e.GetPosition(_box);
        var wait = e.GetDeferral();
        try
        {
            var clip = await Read(e.DataView);
            _box.Select(Paste.IndexAt(_box.Text, at.X, at.Y, i =>
            {
                Rect start = _box.GetRectFromCharacterIndex(i, false), end = _box.GetRectFromCharacterIndex(i, true);
                return (start.Top, start.Bottom, start.Left, Math.Max(start.Left, end.Right));
            }), 0);
            Insert(Paste.From(clip, _isMarkdown(), _images));
        }
        catch (Exception error) { Failed(error); }
        finally { wait.Complete(); }
        _box.Focus(FocusState.Programmatic);
    }

    private void Failed(Exception e)
    {
        Log.Warn("读不了要粘贴的内容", e);
        _hint($"读不了要粘贴的内容：{e.Reason()}");
    }

    private async Task<Clip> Read(DataPackageView data)
    {
        var text = data.Contains(StandardDataFormats.Text) ? await data.GetTextAsync() : "";
        var html = data.Contains(StandardDataFormats.Html) ? await data.GetHtmlFormatAsync() : null;
        // 从浏览器里拖出来的图也算文件，但没有路径，那要看 HTML。
        var files = data.Contains(StandardDataFormats.StorageItems) ? (await data.GetStorageItemsAsync()).Select(item => item.Path).Where(path => path.Length > 0).ToList() : [];
        // Word 和 Excel 的文字也附带一张图，用不着；要它们画出来还很慢。
        IRandomAccessStream? bitmap = files.Count == 0 && string.IsNullOrWhiteSpace(text) && data.Contains(StandardDataFormats.Bitmap) ? await (await data.GetBitmapAsync()).OpenReadAsync() : null;
        return new(text, html is null ? null : html[Math.Max(0, html.IndexOf('<'))..], files.Count > 0 ? files : null, bitmap is null ? null : () => _images.Save(".png", temporary => Picture.SavePng(bitmap, temporary)));
    }

    private void Insert(Pasted pasted)
    {
        if (_box.IsReadOnly) return;
        if (pasted.Hint is { } hint) _hint(hint);
        if (pasted.Text is not { Length: > 0 } text) return;
        var (start, length) = (_box.SelectionStart, _box.SelectionLength);
        var caret = text.Length;
        if (pasted.OnOwnLines) (text, caret) = Paste.OnOwnLines(_box.Text, start, length, text);
        Replace(start, length, text);
        _box.Select(start + caret, 0);
        foreach (var url in pasted.Downloads ?? []) Download(url);
    }

    /// <summary>换掉一段字，记成一步撤销。</summary>
    private void Replace(int start, int length, string text)
    {
        var before = _box.Text;
        _box.Select(start, length);
        _box.SelectedText = text;
        _last = (before, start, length, text, _box.Text);
    }

    private async void Download(string url)
    {
        if (!_downloading.Add(url)) return;
        var name = await _images.Download(url);
        _downloading.Remove(url);
        if (name is null) return;
        var ((text, caret), selected) = (Paste.Swap(_box.Text, _box.SelectionStart, url, name), _box.SelectionLength);
        if (text == _box.Text) return; // 等着的时候删掉了，或者已经投送出去
        // 粘贴以后还没动过正文：退回去重贴一次，撤销时一步撤掉整次粘贴，不会先露出网址。
        if (_last is { } last && last.After == _box.Text)
        {
            _box.Undo();
            if (_box.Text == last.Before) Replace(last.Start, last.Length, Paste.Swap(last.Text, 0, url, name).Text);
            else _box.Redo();
        }
        var old = RichText.ImageMarkdown(url);
        for (var at = _box.Text.IndexOf(old, StringComparison.Ordinal); at >= 0; at = _box.Text.IndexOf(old, StringComparison.Ordinal))
        {
            _box.Select(at, old.Length);
            _box.SelectedText = RichText.ImageMarkdown(name);
        }
        _box.Select(caret, selected);
    }
}
