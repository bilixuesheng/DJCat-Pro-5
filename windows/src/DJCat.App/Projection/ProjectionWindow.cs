using DJCat.App.Display;
using DJCat.App.Shell;
using DJCat.Core.Settings;
using Microsoft.UI.Xaml;

namespace DJCat.App.Projection;

/// <summary>Projection：全屏显示一段文字。</summary>
internal sealed partial class ProjectionWindow(string title, string content, AppSettings settings, Theme theme) : DisplayWindow("投送", settings.Projection, settings.Personalization, theme)
{
    /// <summary>点了“编辑”：窗口关掉，回到编辑器。</summary>
    public event Action? EditRequested;

    protected override string CloseWarning => "关闭后可通过“导入”恢复上次投送内容。";

    protected override bool AlwaysBlack => false;

    protected override FrameworkElement CreateBody(bool windowed, FrameworkElement? previous) =>
        new ProjectionBody(title, content, windowed, settings.Personalization.ThemeColor, previous as ProjectionBody);

    protected override void AddButtons(DisplayFace face) => face.AddButton("\uE70F", "编辑", () =>
    {
        EditRequested?.Invoke();
        Close();
    });
}
