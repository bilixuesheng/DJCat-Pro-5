using DJCat.App.Display;
using DJCat.App.Shell;
using DJCat.Core.Schedule;
using DJCat.Platform;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace DJCat.App.Schedule;

/// <summary>把 Shutdown Prompt 摆到每一块屏幕上，盖在所有窗口上面；在哪块屏幕上点都算。</summary>
/// <param name="shutDown">关掉这台电脑，返回关不了的原因。</param>
internal sealed class ShutdownHost(Theme theme, Func<Task<string?>> shutDown) : IShutdownHost
{
    public void Show(ShutdownPrompt prompt)
    {
        List<(Window Window, StageWindow Stage)> open = [];
        try
        {
            var (screens, main) = (DisplayArea.FindAll(), DisplayArea.Primary.DisplayId);
            for (var i = 0; i < screens.Count; i++) // 这个列表不能用 foreach
            {
                open.Add(Open(prompt, screens[i]));
                open[^1].Stage.Show(activate: screens[i].DisplayId == main);
            }
        }
        catch
        {
            Close();
            throw; // 没让人看见的提醒不能算数
        }
        CloseWhenAnswered();

        async void CloseWhenAnswered()
        {
            await prompt.Answered;
            Close();
        }

        void Close()
        {
            foreach (var (window, stage) in open)
            {
                stage.Dispose();
                window.Close();
                Memory.LetGo(window);
            }
            Ticker.After(TimeSpan.FromSeconds(2), Memory.Collect);
        }
    }

    public Task<string?> ShutDown() => shutDown();

    private (Window, StageWindow) Open(ShutdownPrompt prompt, DisplayArea screen)
    {
        var view = new PromptView(prompt);
        var window = new Window { Title = "定时关机", SystemBackdrop = new Transparent(), Content = view };
        window.AppWindow.IsShownInSwitchers = false;
        if (window.AppWindow.Presenter is OverlappedPresenter presenter) presenter.SetBorderAndTitleBar(false, false);
        theme.Follow(view);
        var stage = new StageWindow(WindowNative.GetWindowHandle(window)) { CoversTaskbar = true, Topmost = true };
        stage.FollowTo(new(screen.OuterBounds.X + screen.OuterBounds.Width / 2, screen.OuterBounds.Y + screen.OuterBounds.Height / 2));
        return (window, stage);
    }
}
