using DJCat.App.Shell;
using DJCat.Core.Markdown;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Block = DJCat.Core.Markdown.Block;

namespace DJCat.App.Markdown;

/// <summary>排好的 Markdown 正文，投送和更新日志共用。自己不滚动。深浅主题一换就重新排，已经读出来的图片接着用。</summary>
public sealed partial class MarkdownView : UserControl
{
    private readonly Block[] _blocks;
    private readonly Pictures _pictures;
    private readonly bool _large, _inert;
    private ElementTheme? _built;
    private MarkdownLook _look = null!;
    private Brush? _tint; // 引用里的字灰一些

    /// <param name="large">投送用的大字。</param>
    /// <param name="inert">不接手指滑动和滚轮：窗口化投送时拖正文是移动窗口。</param>
    internal MarkdownView(string text, Pictures pictures, bool large = false, bool inert = false)
    {
        (_blocks, _pictures, _large, _inert) = (MarkdownReader.Read(text), pictures, large, inert);
        Build();
        Loaded += (_, _) => Build();
        ActualThemeChanged += (_, _) => Build();
    }

    private void Build()
    {
        if (_built == ActualTheme) return;
        _built = ActualTheme;
        _look = new(_large, dark: ActualTheme == ElementTheme.Dark);
        var column = Column(_blocks, _look.BlockSpacing);
        column.Margin = _look.Padding;
        Content = column;
    }

    private StackPanel Column(Block[] blocks, double spacing)
    {
        var column = new StackPanel { Spacing = spacing };
        foreach (var block in blocks) column.Children.Add(Build(block));
        return column;
    }

    private FrameworkElement Build(Block block) => block switch
    {
        ProseBlock { Heading: 1 or 2 } heading => new Border { BorderBrush = _look.Border, BorderThickness = new(0, 0, 0, 1), Padding = new(0, 0, 0, 6), Child = _look.Text(heading.Runs, heading.Heading, _tint) },
        ProseBlock prose => _look.Text(prose.Runs, prose.Heading, _tint),
        PictureBlock picture => new PictureView(picture, _pictures, _look.Text(_look.Body, _tint)),
        CodeBlock code => Code(code),
        QuoteBlock quote => Quote(quote),
        ListBlock list => List(list),
        TableBlock table => new Border { BorderBrush = _look.Border, BorderThickness = new(0, 0, 1, 1), Child = new TablePanel(table, _look, _tint) },
        RuleBlock => new Border { Height = 1, Background = _look.Rule },
        _ => throw new ArgumentOutOfRangeException(nameof(block)),
    };

    private Border Quote(QuoteBlock quote)
    {
        var (outer, color) = (_tint, quote.Alert is { } kind ? _look.Alert(kind) : null);
        if (color is null) _tint = _look.Muted;
        var column = Column(quote.Blocks, 6);
        _tint = outer;
        if (color is not null)
        {
            var title = _look.Text(_look.Body, color);
            (title.Text, title.FontWeight) = (char.ToUpperInvariant(quote.Alert![0]) + quote.Alert[1..], FontWeights.SemiBold);
            var icon = new Viewbox { Width = _look.Body, Height = _look.Body, VerticalAlignment = VerticalAlignment.Center, Child = new Grid { Width = 16, Height = 16, Children = { new Microsoft.UI.Xaml.Shapes.Path { Data = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), AlertIcon(quote.Alert)), Fill = color } } } };
            column.Children.Insert(0, new StackPanel { Orientation = Orientation.Horizontal, Spacing = _look.Body / 2, Children = { icon, title } });
        }
        return new Border { BorderBrush = color ?? _look.Border, BorderThickness = new(6, 0, 0, 0), Padding = new(16, 4, 8, 4), Child = column };
    }

    private StackPanel List(ListBlock list)
    {
        var markers = list.Items.Select(Marker).ToList();
        foreach (var marker in markers) marker.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
        var width = Math.Max(26, Math.Ceiling(markers.Max(m => m.DesiredSize.Width))); // 编号右边对齐，按最宽的那个留地方
        var rows = new StackPanel { Margin = new(8, 0, 0, 0), Spacing = 2 };
        foreach (var (item, marker) in list.Items.Zip(markers))
        {
            var content = Column(item.Blocks, _look.Large ? 0 : 4);
            Grid.SetColumn(content, 1);
            rows.Children.Add(new Grid { ColumnSpacing = 4, ColumnDefinitions = { new() { Width = new(width) }, new() }, Children = { marker, content } });
        }
        return rows;
    }

    private FrameworkElement Marker(ListItem item)
    {
        if (item.Checked is { } on)
        {
            var line = _look.Large ? _look.LineHeight(_look.Body) : _look.Body * 1.33;
            var size = _look.Body * 1.1;
            return new Viewbox
            {
                Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, Math.Max(0, (line - size) / 2), 0, 0),
                Child = new CheckBox { IsChecked = on, IsHitTestVisible = false, IsTabStop = false, Width = 20, MinWidth = 0, Height = 20, MinHeight = 0, Padding = new(0) },
            };
        }
        var text = _look.Text(_look.Body, _tint);
        (text.Text, text.HorizontalAlignment, text.VerticalAlignment, text.TextWrapping) = (item.Number is { } n ? $"{n}." : "•", HorizontalAlignment.Right, VerticalAlignment.Top, TextWrapping.NoWrap);
        if (item.Number is null) text.FontFamily = MarkdownLook.Bullet;
        return text;
    }

    private Border Code(CodeBlock code)
    {
        var text = _look.Text(_look.Body);
        (text.FontFamily, text.TextWrapping, text.Margin) = (MarkdownLook.Code, TextWrapping.NoWrap, new Thickness(10));
        foreach (var (piece, color) in _look.Highlight(code))
        {
            var run = new Run { Text = piece };
            if (color is { } c) run.Foreground = new SolidColorBrush(c.ToColor());
            text.Inlines.Add(run);
        }
        var touchable = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Children = { text } };
        if (_inert) Still(touchable);
        var scroller = new ScrollViewer
        {
            Content = touchable, HorizontalScrollMode = ScrollMode.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };

        var language = _look.Text(_look.LabelSize, _look.Muted);
        (language.Text, language.VerticalAlignment) = (code.Language, VerticalAlignment.Center);
        var copy = new Button { Content = "复制", FontSize = _look.LabelSize, Padding = new(8, 2, 8, 3), HorizontalAlignment = HorizontalAlignment.Right };
        AutomationProperties.SetName(copy, "复制代码");
        copy.Click += (_, _) =>
        {
            var data = new DataPackage();
            data.SetText(code.Text);
            Clipboard.SetContent(data);
        };
        var head = new Grid { Padding = new(10, 4, 6, 4), Children = { language, copy } };
        return new Border { Background = _look.CodeFill, BorderBrush = _look.Border, BorderThickness = new(1), CornerRadius = new(6), Child = new StackPanel { Children = { head, scroller } } };
    }

    /// <summary>不让滚动区接走手指和滚轮，事件留给外面。</summary>
    internal static void Still(UIElement content)
    {
        content.ManipulationMode = Microsoft.UI.Xaml.Input.ManipulationModes.None;
        content.PointerWheelChanged += (_, e) => e.Handled = true;
    }

    // GitHub 自己的 16 像素 octicon。
    private static string AlertIcon(string kind) => kind switch
    {
        "note" => "M0 8a8 8 0 1 1 16 0A8 8 0 0 1 0 8Zm8-6.5a6.5 6.5 0 1 0 0 13 6.5 6.5 0 0 0 0-13ZM6.5 7.75A.75.75 0 0 1 7.25 7h1a.75.75 0 0 1 .75.75v2.75h.25a.75.75 0 0 1 0 1.5h-2a.75.75 0 0 1 0-1.5h.25v-2h-.25a.75.75 0 0 1-.75-.75ZM8 6a1 1 0 1 1 0-2 1 1 0 0 1 0 2Z",
        "tip" => "M8 1.5c-2.363 0-4 1.69-4 3.75 0 .984.424 1.625.984 2.304l.214.253c.223.264.47.556.673.848.284.411.537.896.621 1.49a.75.75 0 0 1-1.484.211c-.04-.282-.163-.547-.37-.847a8.456 8.456 0 0 0-.542-.68c-.084-.1-.173-.205-.268-.32C3.201 7.75 2.5 6.766 2.5 5.25 2.5 2.31 4.863 0 8 0c3.137 0 5.5 2.31 5.5 5.25 0 1.516-.701 2.5-1.358 3.29-.095.115-.184.22-.268.319-.207.245-.383.453-.541.681-.208.3-.33.565-.37.847a.751.751 0 0 1-1.485-.212c.084-.593.337-1.078.621-1.489.203-.292.45-.584.673-.848.075-.088.147-.173.213-.253.561-.679.985-1.32.985-2.304 0-2.06-1.637-3.75-4-3.75ZM5.75 12h4.5a.75.75 0 0 1 0 1.5h-4.5a.75.75 0 0 1 0-1.5ZM6 15.25a.75.75 0 0 1 .75-.75h2.5a.75.75 0 0 1 0 1.5h-2.5a.75.75 0 0 1-.75-.75Z",
        "important" => "M0 1.75C0 .784.784 0 1.75 0h12.5C15.216 0 16 .784 16 1.75v9.5A1.75 1.75 0 0 1 14.25 13H8.06l-2.573 2.573A1.458 1.458 0 0 1 3 14.543V13H1.75A1.75 1.75 0 0 1 0 11.25Zm1.75-.25a.25.25 0 0 0-.25.25v9.5c0 .138.112.25.25.25h2a.75.75 0 0 1 .75.75v2.19l2.72-2.72a.749.749 0 0 1 .53-.22h6.5a.25.25 0 0 0 .25-.25v-9.5a.25.25 0 0 0-.25-.25Zm7 2.25v2.5a.75.75 0 0 1-1.5 0v-2.5a.75.75 0 0 1 1.5 0ZM8 9a1 1 0 1 1 0-2 1 1 0 0 1 0 2Z",
        "warning" => "M6.457 1.047c.659-1.234 2.427-1.234 3.086 0l6.082 11.378A1.75 1.75 0 0 1 14.082 15H1.918a1.75 1.75 0 0 1-1.543-2.575Zm1.763.707a.25.25 0 0 0-.44 0L1.698 13.132a.25.25 0 0 0 .22.368h12.164a.25.25 0 0 0 .22-.368Zm.53 3.996v2.5a.75.75 0 0 1-1.5 0v-2.5a.75.75 0 0 1 1.5 0ZM9 11a1 1 0 1 1-2 0 1 1 0 0 1 2 0Z",
        _ => "M4.47.22A.749.749 0 0 1 5 0h6c.199 0 .389.079.53.22l4.25 4.25c.141.14.22.331.22.53v6a.749.749 0 0 1-.22.53l-4.25 4.25A.749.749 0 0 1 11 16H5a.749.749 0 0 1-.53-.22L.22 11.53A.749.749 0 0 1 0 11V5c0-.199.079-.389.22-.53Zm.84 1.28L1.5 5.31v5.38l3.81 3.81h5.38l3.81-3.81V5.31L10.69 1.5ZM8 4a.75.75 0 0 1 .75.75v3.5a.75.75 0 0 1-1.5 0v-3.5A.75.75 0 0 1 8 4Zm0 8a1 1 0 1 1 0-2 1 1 0 0 1 0 2Z",
    };
}
