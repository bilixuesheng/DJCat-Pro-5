using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Shell;

/// <summary>启动屏：盖满主窗口，正中一个软件图标，主页建好了才淡出。设置里的预览也用它。</summary>
public sealed partial class Splash : UserControl
{
    private readonly TaskCompletionSource _seen = new();

    public Splash()
    {
        InitializeComponent();
        Picture.ImageOpened += (_, _) => _seen.TrySetResult();
        Picture.ImageFailed += (_, _) => _seen.TrySetResult();
    }

    /// <summary>软件图标，图片文件。</summary>
    internal string Logo { set => Picture.Source = ImageFile.Load(value, 96); }

    /// <summary>图标读好了，或者读不出来。</summary>
    internal Task Seen => _seen.Task;
}
