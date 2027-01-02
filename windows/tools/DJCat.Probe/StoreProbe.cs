using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Automation;
using static DJCat.Probe.ShellProbe;

namespace DJCat.Probe;

/// <summary>应用市场：目录和图片、更新、下载和取消、详情、打开、固定到主页、搜索、卸载正在运行的应用，最后把安装位置重置回默认的。</summary>
internal static class StoreProbe
{
    public static void Run(Target target, string shots)
    {
        using var server = new StoreServer(Directory.CreateTempSubdirectory().FullName);
        target.Server = StoreServer.Address;

        // 本机装着旧版的画板，在自己选的安装位置里。
        Directory.CreateDirectory(target.Data);
        string programs = Path.Combine(Path.GetDirectoryName(target.Folder)!, "应用"), board = Path.Combine(programs, "app1"), clock = Path.Combine(programs, "app2");
        Directory.CreateDirectory(board);
        File.WriteAllBytes(Path.Combine(board, StoreServer.Program), StoreServer.Compile(Directory.CreateTempSubdirectory().FullName));
        File.WriteAllText(Path.Combine(board, ".djcat-app.json"), new JsonObject { ["id"] = 1, ["name"] = "画板", ["version"] = "1.0", ["install_dir"] = "app1", ["manifest_revision"] = 1, ["open_action"] = StoreServer.Launch(), ["presets"] = new JsonArray() }.ToJsonString());
        File.WriteAllText(target.SettingsFile, $$$"""{"Personalization": {"ThemeMode": "Light", "ThemeColorPreset": "系统蓝", "BackgroundEffect": "None"}, "HomePage": {"SchemaVersion": 3}, "Software": {"Geometry": "300,60,1100,900"}, "AppStore": {"InstallLocation": {{{System.Text.Json.JsonSerializer.Serialize(programs)}}}}}""");

        var ui = new Ui(target, shots, "store");
        ui.Start();
        Target.Wait("没打开过应用市场，侧边栏上就有点了", () => ui.IsMarked("应用下载"));
        ui.Save("dot");
        Check("电教猫自己没有更新，「设置」上没有点", !ui.IsMarked("设置"));
        ui.Tap("应用下载");
        ui.Find("更新", ControlType.Button);
        Thread.Sleep(1500); // 图片
        ui.Save("installed");
        Check("装着一个，写着能更新", ui.Exists("已安装的软件（1）") && ui.Exists("检查更新"));

        // 开着旧版点更新：先问，下好才关掉它。
        System.Diagnostics.Process.Start(Path.Combine(board, StoreServer.Program), "old");
        Target.Wait("旧版开着", () => Desk.Find("画板 old") != 0);
        ui.Tap("更新", ControlType.Button);
        ui.Find("更新 画板");
        ui.Save("ask");
        ui.Tap("PrimaryButton", ControlType.Button);
        ui.Find("取消更新", ControlType.Button);
        Thread.Sleep(1200);
        ui.Save("updating");
        Check("下载时旧版还开着", Desk.Find("画板 old") != 0);
        ui.Find($"画板 已安装到 {board}。");
        ui.Save("updated");
        Check("都更新了，点就没了", !ui.IsMarked("应用下载"));
        Check("旧版关了，装的是新版", Desk.Find("画板 old") == 0 && File.ReadAllText(Path.Combine(board, ".djcat-app.json")).Contains("\"2.0\""));

        ui.Tap("固定到主页", ControlType.Button);
        Target.Wait("固定存盘", () => ui.Saved("HomePage", "PinnedApplicationCards") is JsonArray { Count: 1 });
        Check("按钮变成取消固定", ui.Exists("取消固定"));

        ui.Tap("推荐");
        Thread.Sleep(600);
        ui.Save("recommended");
        Check("推荐四个", Cards(ui) == 4, $"{Cards(ui)}");
        ui.Tap("全部应用");
        Thread.Sleep(600);
        ui.Save("all");
        Check("目录里的九个都在", Cards(ui) == 9 && ui.Exists("课堂工具 9"), $"{Cards(ui)}");
        Check("这台电脑用不了的写着不支持", ui.Exists("不支持"));

        // 搜索框在标题栏里，点它要能输入，不能变成拖窗口。
        var before = target.Windows().First(w => w.Handle == ui.Window).Rect;
        var (x, y) = Ui.Center(ui.Find("TextBox", ControlType.Edit));
        Touch.Tap(x, y);
        Thread.Sleep(400);
        Check("点搜索框就能输入", AutomationElement.FocusedElement is { } focused && focused.Current.ControlType == ControlType.Edit, AutomationElement.FocusedElement?.Current.ClassName ?? "没有焦点");
        ui.Type("TextBox", "计时");
        Target.Wait("只剩计时器", () => Cards(ui) == 1);
        ui.Save("search");
        Check("窗口没被拖动", target.Windows().First(w => w.Handle == ui.Window).Rect.Equals(before));
        // 去别的页面再回来：搜索框空了，列表也不能还筛着。
        ui.Tap("主页", ControlType.RadioButton);
        Thread.Sleep(600);
        ui.Tap("应用下载", ControlType.RadioButton);
        Target.Wait("回来时九个都在", () => Cards(ui) == 9);
        ui.Type("TextBox", "计时");
        Target.Wait("又只剩计时器", () => Cards(ui) == 1);

        // 详情：下载途中取消，再下载。
        ui.Tap("计时器", ControlType.Button);
        Thread.Sleep(900);
        ui.Save("detail");
        ui.Tap("下载", ControlType.Button);
        ui.Find("取消下载", ControlType.Button);
        Thread.Sleep(900);
        ui.Save("downloading");
        ui.Tap("取消下载", ControlType.Button);
        ui.Find("下载", ControlType.Button);
        Thread.Sleep(500);
        Check("取消以后什么都没装", !Directory.Exists(clock) && !Directory.EnumerateFiles(Path.Combine(target.Data, "AppStoreCache", "downloads")).Any());
        ui.Tap("下载", ControlType.Button);
        ui.Find($"计时器 已安装到 {clock}。");
        Check("安装画板的提示早就收起来了", !ui.Exists($"画板 已安装到 {board}。"));
        Check("装好了", File.Exists(Path.Combine(clock, StoreServer.Program)));
        ui.Tap("打开", ControlType.Button);
        var window = Target.Wait("打开的窗口", () => Desk.Find("画板"));
        Check("运行的是装好的那一份", System.Diagnostics.Process.GetProcessesByName("board").Single().MainModule!.FileName.Equals(Path.Combine(clock, StoreServer.Program), StringComparison.OrdinalIgnoreCase));
        ui.Bring();
        ui.Tap("打开", ControlType.Button);
        Target.Wait("再点只叫到前面", () => Desk.Foreground() == window);
        Check("没有再开一份", System.Diagnostics.Process.GetProcessesByName("board").Length == 1);
        ui.Bring();
        ui.Save("opened");
        ui.Tap("返回", ControlType.Button);
        Thread.Sleep(900);

        // 开着卸载：说明会关掉它，然后真的关掉。
        ui.Tap("已安装");
        ui.Type("TextBox", "计时");
        Target.Wait("只剩计时器", () => ui.Exists("已安装的软件（1 / 2）"));
        ui.Tap("卸载计时器", ControlType.Button);
        ui.Find("确认卸载");
        ui.Save("uninstall");
        ui.Tap("确定", ControlType.Button);
        ui.Find("已卸载");
        Check("程序关了，文件夹没了", System.Diagnostics.Process.GetProcessesByName("board").Length == 0 && !Directory.Exists(clock));
        ui.Tap("清除搜索", ControlType.Button);
        Target.Wait("搜索清掉", () => ui.Exists("已安装的软件（1）"));

        // 主页上固定的卡片，详情里的预设。
        ui.Tap("画板", ControlType.Button);
        Thread.Sleep(900);
        ui.Save("presets");
        ui.Tap("固定到主页空白画板", ControlType.Button);
        ui.Tap("主页");
        ui.Save("home");
        ui.Tap("空白画板", ControlType.Button);
        Target.Wait("预设打开的窗口", () => Desk.Find("画板 blank") != 0);

        // 画板还开着就把安装位置重置回默认的：说明会关掉它，应用整个搬过去，还打得开。
        ui.Bring();
        ui.Tap("设置");
        ui.Tap("应用", ControlType.Button);
        ui.Tap("应用市场", ControlType.Button);
        Thread.Sleep(400);
        ui.Save("location");
        Check("说得出应用装在哪里", ui.Says("应用市场安装的应用都放在这里："));
        ui.Tap("重置", ControlType.Button);
        ui.Find("迁移已安装的应用");
        ui.Save("relocate");
        ui.Tap("开始迁移", ControlType.Button);
        ui.Find("应用迁移完成");
        ui.Save("relocated");
        var moved = Path.Combine(target.Data, "Program", "app1", StoreServer.Program);
        Check("应用搬到了默认位置，旧的没了", File.Exists(moved) && !Directory.Exists(board));
        Check("运行着的先关掉了", Desk.Find("画板 blank") == 0);
        Target.Wait("设置改成默认位置", () => $"{ui.Saved("AppStore", "InstallLocation")}" == "" && ui.Exists("重置"));
        ui.Tap("主页");
        ui.Tap("空白画板", ControlType.Button);
        Target.Wait("搬过去以后还打得开", () => Desk.Find("画板 blank") != 0);
        foreach (var process in System.Diagnostics.Process.GetProcessesByName("board")) process.Kill();

        var log = target.Log();
        Check("日志里没有错误", !log.Contains("| ERROR"), log);
        Check("图片坏了只记日志", log.Contains("broken.png"));
    }

    /// <summary>列表里现在有几张卡片。</summary>
    private static int Cards(Ui ui) => AutomationElement.FromHandle(ui.Window).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "Face")).Cast<AutomationElement>()
        .Count(e => e.Current.Name is "画板" or "计时器" or "直尺" || e.Current.Name.StartsWith("课堂工具"));
}
