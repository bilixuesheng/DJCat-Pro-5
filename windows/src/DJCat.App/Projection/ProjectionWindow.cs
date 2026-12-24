using DJCat.App.Display;
using DJCat.App.Markdown;
using DJCat.App.Shell;
using DJCat.Core.Projection;
using DJCat.Core.Settings;
using Microsoft.UI.Xaml;

namespace DJCat.App.Projection;

/// <summary>Projection：全屏显示标题和正文。</summary>
internal sealed partial class ProjectionWindow : DisplayWindow
{
    private readonly ProjectionSnapshot _snapshot;
    private readonly AppSettings _settings;
    private readonly Pictures _pictures;

    /// <param name="root">正文里图片短名字相对的文件夹。</param>
    public ProjectionWindow(ProjectionSnapshot snapshot, AppSettings settings, Theme theme, string root) : base("投送", settings.Projection, settings.Personalization, theme)
    {
        (_snapshot, _settings, _pictures) = (snapshot, settings, new Pictures(root));
        Closed += (_, _) => _pictures.Dispose();
    }

    /// <summary>点了“编辑”：窗口关掉，回到编辑器。</summary>
    public event Action? EditRequested;

    protected override string CloseWarning => "关闭后可通过“导入”恢复上次投送内容。";

    protected override bool AlwaysBlack => false;

    protected override FrameworkElement CreateBody(bool windowed, FrameworkElement? previous) =>
        new ProjectionBody(_snapshot, windowed, _settings.Personalization.ThemeColor, _pictures, previous as ProjectionBody);

    protected override bool CanResize => true;

    protected override void AddButtons(DisplayFace face)
    {
        face.AddButton("EDIT", "编辑", () =>
        {
            EditRequested?.Invoke();
            Close();
        });
        face.AddButton("MINIMIZE", "最小化", Collapse); // 只有投送能收成悬浮按钮
    }
}
