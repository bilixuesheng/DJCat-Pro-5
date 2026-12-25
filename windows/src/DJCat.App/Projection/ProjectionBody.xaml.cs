using DJCat.App.Markdown;
using DJCat.App.Shell;
using DJCat.Core.Projection;
using DJCat.Core.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DJCat.App.Projection;

/// <summary>投送的标题和正文。全屏时手指和滚轮滚动正文；窗口化时拖正文是移动窗口，只有滚动条能滚。</summary>
public sealed partial class ProjectionBody : UserControl
{
    internal ProjectionBody(ProjectionSnapshot snapshot, bool windowed, Argb themeColor, Pictures pictures, ProjectionBody? previous) : this(snapshot.Title, themeColor, snapshot.IsMarkdown
        ? new MarkdownView(snapshot.Content, pictures, large: true, inert: windowed)
        : new TextBlock { Text = snapshot.Content, FontSize = 34.67, LineHeight = 44, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, TextWrapping = TextWrapping.Wrap })
    {
        if (windowed) MarkdownView.Still(Touchable); // 事件冒泡给窗口去拖
        if (previous is not null)
        {
            var offset = previous.Scroller.VerticalOffset;
            Scroller.Loaded += (_, _) => Scroller.ChangeView(null, offset, null, disableAnimation: true);
        }
    }

    /// <param name="content">标题下面放什么。</param>
    internal ProjectionBody(string title, Argb themeColor, FrameworkElement content)
    {
        InitializeComponent();
        TitleText.Text = title;
        Touchable.Children.Add(content);
        ActualThemeChanged += (_, _) => Tint();
        Loaded += (_, _) => Tint();

        // 深色底上原色往往太暗，用提亮的那档；浅色底上只有纯白看不见，换成黑色。
        void Tint() => TitleText.Foreground = new SolidColorBrush((ActualTheme == ElementTheme.Dark ? AccentPalette.From(themeColor).Primary(dark: true)
            : themeColor is { R: 255, G: 255, B: 255 } ? new Argb(0, 0, 0) : themeColor).ToColor());
    }
}
