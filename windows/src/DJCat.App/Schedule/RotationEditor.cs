using DJCat.App.Home;
using DJCat.App.Preferences;
using DJCat.App.Shell;
using DJCat.Core;
using DJCat.Core.Diagnostics;
using DJCat.Core.Home;
using DJCat.Core.Schedule;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;

namespace DJCat.App.Schedule;

/// <summary>编辑 Wallpaper Rotation：加图、导入文件夹、拖动排序、移除、清空。几百张也只画看得见的那几行。</summary>
internal sealed partial class RotationEditor : Grid
{
    private const double RowHeight = 64, Ahead = 400;
    private readonly string _current;
    private readonly SortPanel _rows = new() { ItemHeight = RowHeight, Gap = 4 };
    private readonly Dictionary<UIElement, string> _paths = [];
    private readonly TextBlock _count = new() { VerticalAlignment = VerticalAlignment.Center }, _said = new() { Style = (Style)Application.Current.Resources["CardCaptionStyle"], TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _empty = new() { Text = "还没有图片。点「添加图片」或「导入文件夹」。", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Style = (Style)Application.Current.Resources["CardCaptionStyle"] };
    private readonly Button _clear = CardFace.Button("DELETE", "清空");
    private readonly CancellationTokenSource _closed = new();

    /// <param name="current">现在桌面上的那张。</param>
    public RotationEditor(IEnumerable<string> paths, string current, Action<List<string>> accept)
    {
        _current = WindowsPath.Key(current);
        Page = new("轮换列表", this, "确定", () =>
        {
            accept([.. Paths]);
            return Task.FromResult<string?>(null);
        });
        RowSpacing = 8;
        var hint = new TextBlock { Text = "按顺序每次换下一张，最后一张之后回到第一张；找不到的图会跳过。拖动左侧手柄调整顺序。", Style = (Style)Application.Current.Resources["CardCaptionStyle"], TextWrapping = TextWrapping.Wrap };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { AddPictures(), ImportFolder(), _clear, _count } };
        var list = new Grid { Children = { new ScrollViewer { Content = _rows, Padding = new(0, 0, 16, 0), Margin = new(0, 0, -16, 0) }, _empty } };
        UIElement[] parts = [hint, bar, _said, list];
        for (var i = 0; i < parts.Length; i++)
        {
            RowDefinitions.Add(new() { Height = i == parts.Length - 1 ? new(1, GridUnitType.Star) : GridLength.Auto });
            SetRow((FrameworkElement)parts[i], i);
            Children.Add(parts[i]);
        }
        Confirmed(_clear, () => $"列表里的 {_rows.Items.Count} 张图片都会移除，图片文件本身不受影响。", "清空", () => Set([]));
        _rows.SetItems([.. paths.Select(Row)]);
        Set([.. _rows.Items]);
        Unloaded += (_, _) => _closed.Cancel();
    }

    public DialogPage Page { get; }

    private IEnumerable<string> Paths => _rows.Items.Select(row => _paths[row]);

    private void Set(UIElement[] rows)
    {
        _rows.SetItems(rows);
        _count.Text = $"共 {rows.Length} 张";
        _clear.IsEnabled = rows.Length > 0;
        (_empty.Visibility, _said.Visibility) = (rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed, _said.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed);
    }

    private void Say(string text) => (_said.Text, _said.Visibility) = (text, Visibility.Visible);

    private void AddAll(IReadOnlyCollection<string> paths, string verb)
    {
        var known = Paths.Select(WindowsPath.Key).ToHashSet();
        var added = paths.Where(p => known.Add(WindowsPath.Key(p))).ToList();
        Say($"已{verb} {added.Count} 张{(added.Count < paths.Count ? $"，跳过 {paths.Count - added.Count} 张重复" : "")}");
        Set([.. _rows.Items, .. added.Select(Row)]);
    }

    private Button AddPictures()
    {
        var button = CardFace.Button("ADD", "添加图片");
        button.Click += async (_, _) =>
        {
            var picked = await Items.Pick(button, async window =>
            {
                var picker = new FileOpenPicker(window);
                foreach (var type in HomeAction.WallpaperTypes) picker.FileTypeFilter.Add(type);
                return (await picker.PickMultipleFilesAsync()).Select(f => f.Path).ToList();
            });
            if (picked is { Count: > 0 }) AddAll(picked, "添加");
        };
        return button;
    }

    private Button ImportFolder()
    {
        var button = CardFace.Button("FOLDER_ADD", "导入文件夹");
        button.Click += async (_, _) =>
        {
            if (await Items.PickFolder(button) is not { } folder) return;
            button.IsEnabled = false;
            Say("正在扫描…");
            try
            {
                var found = await Task.Run(() => WallpaperPlan.Scan(folder, _closed.Token));
                if (found.Count > 0) AddAll(found, "导入");
                else Say("这个文件夹里没有 JPG、PNG 或 BMP 图片");
            }
            catch (OperationCanceledException) { }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say($"读不了这个文件夹：{e.Reason()}"); }
            button.IsEnabled = true;
        };
        return button;
    }

    /// <summary>一行先只占位置，快滚到了才画。</summary>
    private Border Row(string path)
    {
        var row = new Border { Style = (Style)Application.Current.Resources["CardPlateStyle"], Padding = new(8, 0, 12, 0) };
        AutomationProperties.SetName(row, WindowsPath.NameOf(path));
        _paths[row] = path;
        row.EffectiveViewportChanged += Fill;
        return row;

        void Fill(FrameworkElement sender, EffectiveViewportChangedEventArgs e)
        {
            if (e.EffectiveViewport.IsEmpty || e.BringIntoViewDistanceY > Ahead) return;
            row.EffectiveViewportChanged -= Fill;
            var handle = new Border { Style = (Style)Application.Current.Resources["DragHandleStyle"], Child = CardFace.Glyph("MOVE", 16) };
            ToolTipService.SetToolTip(handle, "拖动调整顺序");
            row.Child = Content(row, path, handle);
            _rows.MakeDraggable(row, handle);
        }
    }

    private Grid Content(UIElement row, string path, UIElement handle)
    {
        var file = Environment.ExpandEnvironmentVariables(path);
        var folder = new TextBlock { Text = Path.GetDirectoryName(path) ?? "", TextTrimming = TextTrimming.CharacterEllipsis, Style = (Style)Application.Current.Resources["CardCaptionStyle"] };
        var name = new TextBlock { Text = WindowsPath.NameOf(path), TextTrimming = TextTrimming.CharacterEllipsis };
        var title = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new() { Width = GridLength.Auto }, new() }, Children = { name } };
        if (WindowsPath.Key(path) == _current)
        {
            var badge = new TextBlock { Text = "当前", Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"], Foreground = (Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"], VerticalAlignment = VerticalAlignment.Center };
            SetColumn(badge, 1);
            title.Children.Add(badge);
        }
        var picture = new Border { Width = 64, Height = 40, CornerRadius = new(4), Background = (Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"] };
        ToolTipService.SetToolTip(name, path);
        Look();
        var more = Icon("MORE", "更多操作");
        more.Flyout = new MenuFlyout { Items = { Move("移到最前", rows => [row, .. rows]), Move("移到最后", rows => [.. rows, row]) } };
        var remove = Icon("CLOSE", "移除这张图片");
        remove.Click += (_, _) => Set([.. _rows.Items.Where(r => r != row)]);
        var line = new Grid { ColumnSpacing = 8 };
        UIElement[] cells = [handle, picture, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, folder } }, more, remove];
        for (var i = 0; i < cells.Length; i++)
        {
            line.ColumnDefinitions.Add(new() { Width = i == 2 ? new(1, GridUnitType.Star) : GridLength.Auto });
            SetColumn((FrameworkElement)cells[i], i);
            line.Children.Add(cells[i]);
        }
        return line;

        // 硬盘可能要转起来才答得上，不在界面线程上问。
        async void Look()
        {
            if (await Task.Run(() => File.Exists(file))) picture.Background = new ImageBrush { ImageSource = ImageFile.Load(file, 128), Stretch = Stretch.UniformToFill };
            else (folder.Text, folder.Style) = ($"文件不存在 · {folder.Text}", (Style)Application.Current.Resources["CriticalCaptionStyle"]);
        }

        MenuFlyoutItem Move(string text, Func<IEnumerable<UIElement>, UIElement[]> order)
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += (_, _) => Set(order(_rows.Items.Where(r => r != row).ToList()));
            return item;
        }
    }

    private static Button Icon(string icon, string name)
    {
        var button = new Button { Width = 36, Height = 36, Padding = new(0), Content = CardFace.Glyph(icon, 14), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(button, name);
        ToolTipService.SetToolTip(button, name);
        return button;
    }

    /// <summary>对话框里开不了第二个对话框，就在按钮旁边问一句。</summary>
    private static void Confirmed(Button button, Func<string> question, string yes, Action act)
    {
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 260 };
        var ok = new Button { Content = yes, HorizontalAlignment = HorizontalAlignment.Right, Style = (Style)Application.Current.Resources["DangerButtonStyle"] };
        AutomationProperties.SetName(ok, $"确认{yes}");
        var flyout = new Flyout { Content = new StackPanel { Spacing = 12, Children = { text, ok } } };
        flyout.Opening += (_, _) => text.Text = question();
        ok.Click += (_, _) =>
        {
            flyout.Hide();
            act();
        };
        button.Flyout = flyout;
    }
}
