using DJCat.App.Shell;
using DJCat.Core.AppStore;
using DJCat.Core.Home;
using DJCat.Core.Settings;
using DJCat.Core.Storage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Preferences;

/// <summary>设置 › 应用：开机启动、存储模式、缓存、日志，以及应用市场的安装位置。</summary>
internal static class SoftwareCards
{
    public static void AddTo(SettingSection root, AppSettings settings, Housekeeping keeper, RelocationSession relocation, Notice notify)
    {
        var section = root.Add(new("应用", "SETTING", "启动、更新、存储、缓存、日志和应用市场")).Cards(
            Items.Toggle("UPDATE", "在应用程序启动时检查更新", "新版本将更稳定，并具有更多功能", settings.Software.CheckUpdateAtStartUp),
            Items.Toggle("POWER_BUTTON", "开机启动", "在系统启动时静默运行电教猫 Pro", settings.Software.AutoRun),
            StorageMode(keeper),
            Cache(keeper.Cache, notify),
            Items.Button("FOLDER", "日志", "打开保存运行日志的文件夹", "打开文件夹", _ => keeper.OpenLogs()));
        section.Add(new("应用市场", "APPLICATION", "应用安装位置")).Cards(Location(settings.AppStore.InstallLocation, relocation));
    }

    private static SettingItem Location(Setting<string> setting, RelocationSession relocation)
    {
        var location = relocation.Location;
        return new("FOLDER", "应用安装位置", "", bindings =>
        {
            var (change, reset) = (new Button { Content = "更改" }, new Button { Content = "重置" });
            Follow(bindings, () => (change.IsEnabled, reset.IsEnabled) = (location.State == LocationState.Idle, location.State == LocationState.Idle && !location.IsStandard));
            change.Click += async (_, _) =>
            {
                if (await Items.PickFolder(change) is { } folder) await relocation.Change(folder);
            };
            reset.Click += async (_, _) => await relocation.Change("");
            return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { change, reset } };
        })
        {
            Describe = (bindings, write) => Follow(bindings, () => write($"应用市场安装的应用都放在这里：{location.Folder}{location.State switch
            {
                LocationState.Checking => " · 正在检查…",
                LocationState.Relocating => " · 正在迁移…",
                LocationState.Cleaning => " · 正在清理旧位置…",
                _ => location.IsStandard ? "（默认）" : location.IsAvailable ? "" : "（不可用）",
            }}")),
        };

        void Follow(Bindings bindings, Action refresh)
        {
            bindings.Follow(setting, _ => refresh());
            location.StateChanged += refresh;
            bindings.OnDispose(() => location.StateChanged -= refresh);
            bindings.Shown += refresh; // 自定义的位置可能刚插回来
        }
    }

    private static SettingItem StorageMode(Housekeeping keeper)
    {
        var (now, other) = keeper.Storage.Modes;
        return Items.Button("SYNC", "配置存储模式", $"安装版将配置和应用数据保存在用户目录；便携版保存在程序旁，适用于系统盘有还原的情况。当前：{now}（{keeper.Storage.Folder.Root}）", $"切换到{other}", async button =>
        {
            (button.IsEnabled, button.Content) = (false, "正在检查…"); // 应用装得多时，量大小要好几秒
            await keeper.SwitchStorage();
            (button.IsEnabled, button.Content) = (true, $"切换到{other}");
        });
    }

    private static SettingItem Cache(AppCache cache, Notice notify) => new("FOLDER", "缓存", "应用图片、临时安装包和运行日志；清理不影响设置和已安装的应用", bindings =>
    {
        var size = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var clear = new Button { IsEnabled = false, Content = new FontIcon { Glyph = IconLibrary.Glyph("DELETE"), FontSize = 16 } };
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
                (size.Text, clear.IsEnabled) = ("正在清理…", false);
                problem = await cache.Clear();
                Measure();
            }
            if (problem is null) notify(InfoBarSeverity.Success, "缓存已清理", "应用图片、临时安装包和日志已删除。", 3);
            else notify(InfoBarSeverity.Error, "清理失败", problem, 4);
        };
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { size, clear } };
    });
}
