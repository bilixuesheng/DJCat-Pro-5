using DJCat.App.Shell;
using DJCat.Core.Home;
using DJCat.Core.Settings;
using DJCat.Core.Storage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Preferences;

/// <summary>设置 › 应用：开机启动、存储模式、缓存和日志。</summary>
internal static class SoftwareCards
{
    public static void AddTo(SettingSection root, SoftwareSettings s, Housekeeping keeper, Notice notify) =>
        root.Add(new("应用", "SETTING", "启动、存储、缓存和日志")).Cards(
            Items.Toggle("VPN", "开机启动", "在系统启动时静默运行电教猫 Pro", s.AutoRun),
            StorageMode(keeper),
            Cache(keeper.Cache, notify),
            Items.Button("FOLDER", "日志", "打开保存运行日志的文件夹", "打开文件夹", _ => keeper.OpenLogs()));

    private static SettingItem StorageMode(Housekeeping keeper)
    {
        var (now, other) = keeper.Folder.IsPortable ? ("便携版", "安装版") : ("安装版", "便携版");
        return Items.Button("SYNC", "配置存储模式", $"安装版将配置和应用数据保存在用户目录；便携版保存在程序旁，适用于系统盘有还原的情况。当前：{now}（{keeper.Folder.Root}）", $"切换到{other}", async button =>
        {
            if (await Dialogs.Ask(button, "切换配置存储模式", $"确定切换到{other}吗？\n\n数据会复制到新位置，程序随后退出；重新打开后生效。", "确定")) keeper.SwitchStorage();
        });
    }

    private static SettingItem Cache(AppCache cache, Notice notify) => new("FOLDER", "缓存", "应用图片、临时安装包和运行日志；清理不影响设置和已安装的应用", bindings =>
    {
        var size = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var clear = new Button { IsEnabled = false, Content = new FontIcon { Style = (Style)Application.Current.Resources["LibraryIconStyle"], Glyph = IconLibrary.Glyph("DELETE"), FontSize = 16 } };
        AutomationProperties.SetName(clear, "清除缓存");
        ToolTipService.SetToolTip(clear, "清除缓存");
        async void Measure()
        {
            var bytes = await Task.Run(() => cache.Size);
            (size.Text, clear.IsEnabled) = (AppCache.Describe(bytes), bytes > 0);
        }
        Measure();
        bindings.Shown += Measure;
        clear.Click += async (_, _) =>
        {
            var problem = cache.Problem; // 正在下载时直接说，不先问一句再拒绝
            if (problem is null)
            {
                if (!await Dialogs.Ask(clear, "清除缓存", "将删除应用图片、临时安装包和运行日志，日志删除后无法找回。\n\n设置和已安装的应用不受影响。", "清除")) return;
                problem = await Task.Run(cache.Clear);
                Measure();
            }
            if (problem is null) notify(InfoBarSeverity.Success, "缓存已清理", "应用图片、临时安装包和日志已删除。", 3);
            else notify(InfoBarSeverity.Error, "清理失败", problem, 4);
        };
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { size, clear } };
    });
}
