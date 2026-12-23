using DJCat.Platform;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace DJCat.App.Shell;

/// <summary>临时的：一扇窗口只带一样东西，看是哪一样让它放不掉。</summary>
internal sealed partial class Mini : Window
{
    private static readonly List<Mini> Open = [];
    private readonly string _what;
    private readonly Grid _root = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Teal) };
    private int _count;

    private Mini(string what)
    {
        _what = what;
        Content = _root;
        AppWindow.MoveAndResize(new(1500, 20 + 80 * Open.Count, 300, 80));
        switch (what)
        {
            case "Closing": AppWindow.Closing += OnClosing; break;
            case "Closing不断开": AppWindow.Closing += OnClosing; break;
            case "标题栏": ExtendsContentIntoTitleBar = true; SetTitleBar(_root); break;
            case "Frame":
                var frame = new Frame { IsNavigationStackEnabled = false };
                _root.Children.Add(frame);
                frame.Navigate(typeof(HostPage));
                break;
            case "SizeChanged": _root.SizeChanged += (_, _) => _count++; break;
            case "LayoutUpdated": _root.LayoutUpdated += (_, _) => _count++; break;
            case "ActualThemeChanged": _root.ActualThemeChanged += (_, _) => _count++; break;
            case "材质": SystemBackdrop = new MicaBackdrop(); break;
            case "Visual":
                var visual = ElementCompositionPreview.GetElementVisual(_root);
                visual.Clip = visual.Compositor.CreateInsetClip();
                break;
            case "非客户区": InputNonClientPointerSource.GetForWindowId(AppWindow.Id).SetRegionRects(NonClientRegionKind.Passthrough, [new(0, 0, 10, 10)]); break;
            case "Activated": Activated += (_, _) => _count++; break;
        }
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs e) => e.Cancel = true;

    public static void OpenAll()
    {
        foreach (var what in (string[])["空", "Closing", "Closing不断开", "标题栏", "Frame", "SizeChanged", "LayoutUpdated", "ActualThemeChanged", "材质", "Visual", "非客户区", "Activated"])
        {
            var mini = new Mini(what);
            Open.Add(mini);
            mini.Activate();
        }
    }

    public static void CloseAll()
    {
        foreach (var mini in Open)
        {
            if (mini._what == "Closing") mini.AppWindow.Closing -= mini.OnClosing;
            mini.Close();
            Memory.LetGo(mini, mini._what);
        }
        Open.Clear();
    }
}
