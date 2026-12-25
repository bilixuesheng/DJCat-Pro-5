using DJCat.App.Home;
using DJCat.App.Shell;
using DJCat.Core.Home;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;

namespace DJCat.App.Credits;

/// <summary>特别鸣谢。名单照 Pro 5，说明有两处由作者另写，加上 Pro 6 用到的开源组件；许可证全文在 <c>Assets/licenses.txt</c>。</summary>
public sealed partial class CreditsPage : Page, IReleasable
{
    private sealed record Link(string Text, string Icon, string Url)
    {
        public static Link GitHub(string path) => new("GitHub", "GITHUB", $"https://github.com/{path}");
        public static Link Site(string url, string text = "官网") => new(text, "GLOBE", url);
        public static Link Bilibili(string id) => new("bilibili", "VIDEO", $"https://space.bilibili.com/{id}");
    }

    /// <param name="Avatar"><c>Assets/Support</c> 里的图片。GUI技术那几张取自它们自己的 NuGet 包，ColorCode 没有，用它所属的 Community Toolkit 的。</param>
    private sealed record Entry(string Name, string Avatar, string Description, params Link[] Links);

    private static readonly (string Title, Entry[] Entries)[] s_groups =
    [
        ("技术支持",
        [
            new("Ghost Downloader", "ghd.png", "没有他就没有电教猫 Pro 5", // 说的就是 Pro 5，不跟着版本号改
                Link.GitHub("XiaoYouChR/Ghost-Downloader-3"), Link.Site("https://gd.xychr.com")),
            new("晓游ChR", "chr.jpg", "Ghost Downloader 开发者", Link.GitHub("XiaoYouChR"), Link.Bilibili("437313511")),
            new("ChatGPT CodeX", "codex.png", "辅助开发了 电教猫 Pro 5.0.0 之前的版本", Link.Site("https://openai.com/codex/")),
            new("Claude Code", "claude.png", "ANTHROP\\C 公司打造的编程工具", Link.Site("https://claude.com/product/claude-code")),
            new("Gemini", "gemini.png", "辅助参与了 电教猫 Pro 5 Beta Pre.11 以前的版本，并开发了 电教猫 Pro 4 及之前的官网", Link.Site("https://gemini.google.com/")),
            new("DeepSeek", "deepseek.png", "辅助开发了 电教猫 Pro 4 及以前的版本", Link.Site("https://chat.deepseek.com/")),
        ]),
        ("鸣谢",
        [
            new("班主任李老师", "nsfz.jpg", "提出新功能并同意我们使用", Link.Site("https://李子扬.top", "网页")),
            new("丁*腾", "nsfz.jpg", "持续关注新功能更新并试用"),
            new("冯*桓", "nsfz.jpg", "保持试用 电教猫 Pro 并提出新功能与建议"),
            new("陈*铮", "nsfz.jpg", "保持试用 电教猫 Pro 并提出新功能与建议"),
            new("龙ger_longer", "longer.jpg", "将 电教猫 Pro 刊登在自己网站的广告上", Link.GitHub("0xlonger"), Link.Site("https://lgr.pages.dev", "网页"), Link.Bilibili("3493110082439389")),
        ]),
        ("GUI技术",
        [
            new("WinUI 3", "winui.png", "电教猫的界面", Link.GitHub("microsoft/microsoft-ui-xaml")),
            new(".NET", "dotnet.png", "电教猫的运行时", Link.GitHub("dotnet/runtime")),
            new("Markdig", "markdig.png", "投送的 Markdown 解析", Link.GitHub("xoofx/markdig")),
            new("ColorCode", "toolkit.png", "投送里代码的颜色", Link.GitHub("CommunityToolkit/ColorCode-Universal")),
        ]),
    ];

    public CreditsPage()
    {
        InitializeComponent();
        foreach (var (title, entries) in s_groups)
        {
            var rows = new StackPanel { Padding = new(14, 16, 14, 18), Spacing = 8, Children = { new TextBlock { Text = title, Style = (Style)Application.Current.Resources["SubtitleTextStyle"] } } };
            foreach (var entry in entries) rows.Children.Add(Row(entry));
            Groups.Children.Add(new Border { Style = (Style)Application.Current.Resources["CardPlateStyle"], Child = rows });
        }
    }

    bool IReleasable.CanRelease => true;
    public void Dispose() { }

    private static Grid Row(Entry entry)
    {
        // 不用 PersonPicture：它在透明的图片后面垫一层灰底。
        var portrait = new Ellipse
        {
            Width = 34, Height = 34, VerticalAlignment = VerticalAlignment.Center,
            Fill = new ImageBrush { Stretch = Stretch.UniformToFill, ImageSource = new BitmapImage(new($"ms-appx:///Assets/Support/{entry.Avatar}")) { DecodePixelType = DecodePixelType.Logical, DecodePixelWidth = 34 } },
        };
        var text = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = entry.Name },
                new TextBlock { Text = entry.Description, TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["CardCaptionStyle"] },
            },
        };
        var links = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var link in entry.Links)
            links.Children.Add(new HyperlinkButton
            {
                NavigateUri = new(link.Url),
                Content = CardFace.Labeled(link.Icon, link.Text),
            });
        Grid.SetColumn(text, 1);
        Grid.SetColumn(links, 2);
        return new()
        {
            MinHeight = 52, ColumnSpacing = 8, ColumnDefinitions = { new() { Width = GridLength.Auto }, new(), new() { Width = GridLength.Auto } },
            Children = { portrait, text, links },
        };
    }
}
