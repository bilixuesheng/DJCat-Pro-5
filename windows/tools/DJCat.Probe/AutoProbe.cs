using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Automation;
using System.Windows.Media;
using Microsoft.Win32;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using static DJCat.Probe.ShellProbe;

namespace DJCat.Probe;

/// <summary>自动任务：启动时、到点、每隔多久、守护和退出时都真的做一遍；再从界面上新建和修改。</summary>
internal static class AutoProbe
{
    public static void Run(Target target, string shots)
    {
        Directory.CreateDirectory(target.Data);
        var folder = Directory.CreateTempSubdirectory().FullName;
        string Proof(string name) => Path.Combine(folder, name + ".txt");
        StoreServer.Compile(folder);
        var program = Path.Combine(folder, StoreServer.Program);
        string[] pictures = [.. new[] { ("没有这张.png", (Color?)null), ("一.png", Colors.SteelBlue), ("二.png", Colors.SeaGreen) }.Select(p =>
        {
            var file = Path.Combine(folder, p.Item1);
            if (p.Item2 is { } color) File.WriteAllBytes(file, StoreServer.Picture(640, 360, color, Colors.White));
            return file;
        })];

        // 开机静默启动：主窗口一直不开，照样做事。
        var due = DateTime.Today.AddSeconds((int)DateTime.Now.TimeOfDay.TotalSeconds + 14);
        JsonObject guard = Task("守着画板", o => (o["trigger"], o["program"]) = ("guard", new JsonObject { ["target"] = program, ["arguments"] = "常驻", ["working_dir"] = "" })),
            rotation = Task("换壁纸", o => (o["trigger"], o["mode"], o["start"], o["interval"], o["wallpaper"]) = ("interval", "wallpaper", Moment(due.AddSeconds(2)), new JsonObject { ["value"] = 1, ["unit"] = "day" },
                new JsonObject { ["mode"] = "rotation", ["fixed"] = "", ["rotation"] = new JsonArray([.. pictures.Select(p => (JsonNode)p)]) }));
        Write("Light", guard, rotation,
            Happens("启动时", "startup", Shell(Proof("启动"))), Happens("静默启动时", "silent-startup", Shell(Proof("静默"))),
            At("开时钟", due, "全屏时钟"), At("关时钟", due.AddSeconds(5), "全屏时钟", "close"), At("失效的", due.AddSeconds(9), "custom:不存在"));
        target.Start("--silence");
        Target.Wait("启动时的动作", () => File.Exists(Proof("启动")) && File.Exists(Proof("静默")), 20);
        Target.Wait("到点打开时钟", () => target.Windows().Any(w => w.Title == "全屏时钟"), 30);
        var late = DateTime.Now - due;
        Check("准点", late.TotalSeconds is > -0.1 and < 3, $"差 {late.TotalSeconds:F2} 秒");
        Target.Wait("轮换跳过找不到的那张", () => Wallpaper().EndsWith("一.png"), 10);
        var ui = new Ui(target, shots, "auto");
        Target.Wait("记住轮换到了哪张", () => ui.Saved("Schedule", "HomeCardTaskState")?[(string)rotation["id"]!]?["wallpaper"]?.ToString().EndsWith("一.png"), 10);
        ui.Save("clock");
        Target.Wait("到点关掉时钟", () => target.Windows().All(w => w.Title != "全屏时钟"), 15);
        ui.Reopen();
        ui.Find("自动任务执行失败");
        ui.Save("failed-notice");
        Check("开机一分钟内只看不开", Guarded() is null);
        target.Process.Kill();
        target.Process.WaitForExit();

        // 平时启动：守着的程序不在就打开，关掉了再打开。
        ui.Start();
        var first = Target.Wait("打开守着的程序", Guarded, 20);
        Check("一天才到一次，重新打开不再换", Wallpaper().EndsWith("一.png"), Wallpaper());
        Thread.Sleep(1000); // 刚冒出来就关的话，电教猫那边还没启动完，会当成打不开
        first.Kill();
        Target.Wait("关掉了又打开", () => Guarded() is { } again && again.Id != first.Id, 20);
        ui.Tap("自动任务", ControlType.Button);
        ui.Find($"进程守护 · {StoreServer.Program}");
        ui.Save("list");

        // 新建：关闭电教猫时，等一秒再写个文件。
        ui.Tap("添加自动任务", ControlType.Button);
        Thread.Sleep(500);
        ui.Save("new");
        Check("先选好第一张主页卡片", Selected("主页卡片") == "全屏投送", Selected("主页卡片"));
        ui.Type("任务名称", "善后");
        ui.Pick("触发时机", "软件行为");
        ui.Pick("软件行为", "电教猫关闭时");
        ui.Pick("任务类型", "自定义");
        ui.Tap("添加", ControlType.Button);
        ui.Find("至少添加一个动作");
        AddAction("等待");
        ui.Tap("PrimaryButton", ControlType.Button);
        AddAction("执行 Shell 命令");
        ui.Type("命令", $"echo done>\"{Proof("退出")}\"");
        ui.Save("action");
        ui.Tap("PrimaryButton", ControlType.Button);
        ui.Scroll(100);
        ui.Save("new-actions");
        ui.Tap("添加", ControlType.Button);
        Target.Wait("新任务存进设置，排在最前", () => Tasks() is [{ } added, ..] && (string?)added["name"] == "善后" && (string?)added["event"] == "quit" && added["actions"]!.AsArray().Select(a => (string?)a!["type"]).SequenceEqual(["delay", "shell"]));
        Thread.Sleep(600);

        // 新建：轮换壁纸，在对话框里再打开一页。
        ui.Tap("添加自动任务", ControlType.Button);
        ui.Type("任务名称", "每天换一张");
        ui.Pick("触发时机", "间隔时间");
        ui.Save("new-interval");
        ui.Pick("任务类型", "更换壁纸");
        ui.Pick("怎么换", "按列表轮换");
        ui.Reveal("编辑轮换列表");
        ui.Tap("编辑轮换列表", ControlType.Button);
        ui.Tap("添加图片", ControlType.Button);
        HomeProbe.ChooseFile(target, ui, pictures[2]);
        ui.Find("已添加 1 张");
        ui.Tap("添加图片", ControlType.Button);
        HomeProbe.ChooseFile(target, ui, pictures[1]);
        ui.Find("共 2 张");
        ui.Save("rotation");
        ui.Tap("PrimaryButton", ControlType.Button);
        ui.Tap("PrimaryButton", ControlType.Button);
        Target.Wait("轮换列表存进设置", () => Tasks() is [{ } added, ..] && added["wallpaper"]!["rotation"]!.AsArray().Select(p => Path.GetFileName((string)p!)).SequenceEqual(["二.png", "一.png"]));
        Thread.Sleep(600);

        // 已有的：路径不合格不存，放回原来的。
        ui.Expand("守着画板");
        ui.Scroll(100);
        ui.Save("guard");
        ui.Tap("守护程序", ControlType.Edit);
        ui.Type("守护程序", @"C:\没有这个程序.exe");
        Input.Key(VIRTUAL_KEY.VK_RETURN);
        ui.Find("无法保存");
        Check("放回原来的路径", ((ValuePattern)ui.Find("守护程序", ControlType.Edit).GetCurrentPattern(ValuePattern.Pattern)).Current.Value == program);
        Check("设置里没变", Tasks()!.Any(t => (string?)t!["program"]?["target"] == program));

        // 退出：先放手，做完“关闭时”的任务再走，守着的程序不再拉起来。
        QuitFromTray(target);
        Check("退出前做完了任务", File.Exists(Proof("退出")));
        Guarded()?.Kill();
        Thread.Sleep(7000);
        Check("退出以后不再守着", Guarded() is null);

        Write("Dark", (JsonObject)guard.DeepClone(), (JsonObject)rotation.DeepClone());
        ui.Start();
        ui.Tap("自动任务", ControlType.Button);
        ui.Expand("换壁纸");
        ui.Save("dark");
        target.Process.Kill();
        Guarded()?.Kill();
        var log = target.Log();
        Check("日志里没有错误", !log.Contains("| ERROR"), log);

        void AddAction(string kind)
        {
            ui.Reveal("添加动作");
            ui.Tap("添加动作", ControlType.Button);
            ui.Tap(kind, ControlType.MenuItem);
            Thread.Sleep(400);
        }

        Process? Guarded() => Process.GetProcessesByName(Path.GetFileNameWithoutExtension(program)).FirstOrDefault(p => !p.HasExited);

        JsonArray? Tasks() => ui.Saved("Schedule", "HomeCardTasks") as JsonArray;

        string Selected(string combo) => ((SelectionPattern)ui.Find(combo, ControlType.ComboBox).GetCurrentPattern(SelectionPattern.Pattern)).Current.GetSelection() is [{ } one, ..] ? one.Current.Name : "";

        static string Wallpaper() => Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", "") as string ?? "";

        static string Moment(DateTime time) => time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

        static JsonObject Shell(string file) => new() { ["id"] = "1", ["type"] = "shell", ["command"] = $"echo done>\"{file}\"", ["working_dir"] = "", ["wait"] = true, ["show_console"] = false };

        // 照 Pro 5 存任务的写法。
        static JsonObject Task(string name, Action<JsonObject> fill)
        {
            var o = new JsonObject
            {
                ["id"] = Guid.NewGuid().ToString("N"), ["name"] = name, ["time"] = "08:00:00", ["weeks"] = new JsonArray(0, 1, 2, 3, 4, 5, 6), ["enabled"] = true, ["trigger"] = "time", ["event"] = "startup",
                ["mode"] = "existing", ["operation"] = "open", ["targetKey"] = "", ["targetTitle"] = "", ["actions"] = new JsonArray(),
            };
            fill(o);
            return o;
        }

        static JsonObject Happens(string name, string what, JsonObject action) => Task(name, o => (o["trigger"], o["event"], o["mode"], o["actions"]) = ("application", what, "custom", new JsonArray(action)));

        static JsonObject At(string name, DateTime time, string card, string operation = "open") =>
            Task(name, o => (o["time"], o["targetKey"], o["targetTitle"], o["operation"]) = (time.ToString("HH:mm:ss", CultureInfo.InvariantCulture), card, card, operation));

        void Write(string theme, params JsonNode[] tasks) => File.WriteAllText(target.SettingsFile, new JsonObject
        {
            ["Personalization"] = new JsonObject { ["ThemeMode"] = theme, ["ThemeColorPreset"] = "系统蓝" }, ["HomePage"] = new JsonObject { ["SchemaVersion"] = 3 },
            ["Software"] = new JsonObject { ["Geometry"] = "300,60,1100,900" }, ["Time"] = new JsonObject { ["SyncEnabled"] = false }, ["Schedule"] = new JsonObject { ["HomeCardTasks"] = new JsonArray(tasks) },
        }.ToJsonString());
    }
}
