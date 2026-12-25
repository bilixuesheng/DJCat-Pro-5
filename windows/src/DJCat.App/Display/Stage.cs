using System.Drawing;
using DJCat.App.Shell;
using DJCat.Platform;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinRT.Interop;

namespace DJCat.App.Display;

/// <summary>占满一块屏幕的透明窗口，没有标题栏，也不进任务栏和 Alt+Tab。用完要放掉。</summary>
internal sealed partial class Stage : IDisposable
{
    public Stage(string title, Control content, Theme theme, Point screen)
    {
        Window = new Window { Title = title, SystemBackdrop = new Transparent(), Content = content };
        Window.AppWindow.IsShownInSwitchers = false;
        if (Window.AppWindow.Presenter is OverlappedPresenter presenter) presenter.SetBorderAndTitleBar(false, false);
        theme.Follow(content);
        Frame = new StageWindow(WindowNative.GetWindowHandle(Window)) { Topmost = true };
        Frame.FollowTo(screen);
    }

    public Window Window { get; }
    public StageWindow Frame { get; }

    public void Dispose()
    {
        Frame.Dispose();
        Window.Close();
        Memory.LetGo(Window);
        Ticker.After(TimeSpan.FromSeconds(2), Memory.Collect);
    }
}
