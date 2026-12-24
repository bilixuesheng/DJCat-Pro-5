using System.Drawing;
using DJCat.App.Display;
using DJCat.App.Shell;
using DJCat.Core.Schedule;
using Microsoft.UI.Windowing;

namespace DJCat.App.Schedule;

/// <summary>把 Shutdown Prompt 摆到每一块屏幕上，盖在所有窗口上面；在哪块屏幕上点都算。</summary>
/// <param name="shutDown">关掉这台电脑，返回关不了的原因。</param>
internal sealed class ShutdownHost(Theme theme, Func<Task<string?>> shutDown) : IShutdownHost
{
    public void Show(ShutdownPrompt prompt)
    {
        List<Stage> open = [];
        try
        {
            var (screens, main) = (DisplayArea.FindAll(), DisplayArea.Primary.DisplayId);
            for (var i = 0; i < screens.Count; i++) // 这个列表不能用 foreach
            {
                var area = screens[i].OuterBounds;
                var stage = new Stage("定时关机", new PromptView(prompt), theme, new Point(area.X + area.Width / 2, area.Y + area.Height / 2)) { Frame = { CoversTaskbar = true } };
                open.Add(stage);
                stage.Frame.Show(activate: screens[i].DisplayId == main);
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
            foreach (var stage in open) stage.Dispose();
        }
    }

    public Task<string?> ShutDown() => shutDown();
}
