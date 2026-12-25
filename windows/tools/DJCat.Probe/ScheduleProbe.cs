using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Automation;
using static DJCat.Probe.ShellProbe;

namespace DJCat.Probe;

/// <summary>定时播报：到点真的响、任务的新建和修改、Pro 5 存的任务照样认得。CI 上没有音箱，放不放得出声只记下来，不算错。</summary>
internal static class ScheduleProbe
{
    public static void Run(Target target, string shots)
    {
        Directory.CreateDirectory(target.Data);
        // 主窗口一次都没打开过，到点也要播。
        var due = DateTime.Today.AddSeconds((int)DateTime.Now.TimeOfDay.TotalSeconds + 12);
        JsonObject bell = Task("到点", due, "预设: 上课铃"), missing = Task("找不到", due.AddSeconds(1), "本地音频"), edge = Task("早安", due.AddHours(-2), "Edge TTS（需要联网）");
        (missing["file"], edge["content"], edge["voice"], edge["weeks"]) = (@"C:\没有这个文件.mp3", "同学们早上好。", "zh-CN-YunxiNeural", new JsonArray(0, 1, 2, 3, 4));
        Write("Light", bell, missing, edge);
        target.Start("--silence");
        Target.Wait("到点播报", () => target.Log().Contains("播报“到点”"), 40);
        var late = DateTime.Now - due;
        Check("准点", late.TotalSeconds is > -0.1 and < 1.5, $"差 {late.TotalSeconds:F2} 秒");
        Target.Wait("播完或说清楚为什么没播成", () => target.Log().Contains("播报“找不到”失败"), 60);
        Check("主窗口没有自己跳出来", target.MainWindow() == 0);
        Report("上课铃");

        var ui = new Ui(target, shots, "schedule");
        ui.Reopen();
        ui.Find("“找不到”播报失败");
        ui.Save("failed-notice"); // 藏着时出的错，打开以后还看得到
        ui.Tap("定时播报", ControlType.Button);
        ui.Find($"触发时间: {due:HH:mm:ss}");
        ui.Save("list");

        // 新建：各种来源各有各的项。
        ui.Tap("添加播报任务", ControlType.Button);
        Thread.Sleep(500);
        Check("预设铃声不问朗读内容", !ui.Exists("朗读内容") && !ui.Exists("音频文件"));
        ui.Save("new");
        ui.Type("任务名称", "放学");
        // 选了 Edge TTS 会去问音色：列表回来以后，焦点和页面都该留在原处。
        ui.Pick("播报类型", "Edge TTS（需要联网）");
        ui.Watch("等音色回来", 3000);
        var focused = Ui.Focused;
        ui.Scroll(100);
        ui.Watch("滚到底以后", 2000);
        ui.Save("new-edge");
        Check("问音色不会抢走焦点", focused == "播报类型", $"跑到了“{focused}”");
        Check("滚到底就停在底下", ui.Scrolled() > 90, $"在 {ui.Scrolled():F1}%，焦点在“{Ui.Focused}”");
        ui.Pick("播报类型", "本地音频");
        Check("本地音频才要选文件", ui.Exists("选择文件") && !ui.Exists("朗读内容"));
        ui.Pick("播报类型", "系统TTS");
        ui.Type("朗读内容", "放学了，请同学们收拾好书包。");
        ui.Save("new-speech");
        ui.Tap("添加", ControlType.Button);
        Target.Wait("新任务存进设置，排在最前", () => Tasks() is [{ } first, ..] all && all.Count == 4 && (string?)first!["name"] == "放学" && (string?)first["type"] == "系统TTS");
        Thread.Sleep(600);

        // 已有的任务展开就能改，改了当场存。
        ui.Expand("放学");
        ui.Save("expanded");
        ui.Tap("星期日", ControlType.Button);
        ui.Type("任务名称", "放学铃");
        Target.Wait("改动存进设置", () => Tasks()![0] is { } t && (string?)t["name"] == "放学铃" && t["weeks"]!.AsArray().Count == 6);
        ui.Scroll(100);
        ui.Save("expanded-bottom");
        TryOut("放学铃");
        ui.Expand("放学铃");

        // Edge TTS：真的去问音色、合成一次。
        ui.Expand("早安");
        ui.Scroll(100);
        var voices = ui.Find("音色", ControlType.ComboBox);
        Target.Wait("音色列表", () => Items(voices) > 5, 30);
        ui.Save("voices");
        Check("存着的音色还选着", Selected(voices) == "云希（普通话 · 男声）", Selected(voices));
        TryOut("早安");
        Check("音色没有被改掉", (string?)Tasks()![3]!["voice"] == "zh-CN-YunxiNeural");
        Target.Wait("失败的提示收起来", () => !ui.Exists("“早安”播报失败")); // 它盖着右下角的按钮
        ui.Tap("删除任务", ControlType.Button);
        Target.Wait("删掉", () => Tasks()!.Count == 3 && !ui.Exists("早安"));

        ui.Tap("总开关", ControlType.Button);
        Target.Wait("总开关存进设置", () => (bool?)ui.Saved("Schedule", "BroadcastTasksEnabled") == false);
        Check("关着时不能新建", !ui.Find("添加播报任务", ControlType.Button).Current.IsEnabled);
        ui.Save("off");
        target.Process.Kill();
        target.Process.WaitForExit();

        Write("Dark", (JsonObject)bell.DeepClone(), (JsonObject)edge.DeepClone());
        ui.Start();
        ui.Tap("定时播报", ControlType.Button);
        ui.Expand("早安");
        ui.Save("dark");
        ui.Tap("返回", ControlType.Button);
        ui.Find("主页", ControlType.RadioButton);
        var log = target.Log();
        Check("日志里没有错误", !log.Contains("| ERROR"), log);

        // 照 Pro 5 存任务的写法。
        static JsonObject Task(string name, DateTime time, string type) => new()
        {
            ["name"] = name, ["time"] = time.ToString("HH:mm:ss", CultureInfo.InvariantCulture), ["weeks"] = new JsonArray(0, 1, 2, 3, 4, 5, 6), ["type"] = type,
            ["content"] = "", ["file"] = "", ["repeat"] = 1, ["volume"] = 60, ["voice"] = "zh-CN-XiaoxiaoNeural", ["enabled"] = true,
        };

        void Write(string theme, params JsonNode[] tasks) => File.WriteAllText(target.SettingsFile, new JsonObject
        {
            ["Personalization"] = new JsonObject { ["ThemeMode"] = theme, ["ThemeColorPreset"] = "系统蓝" }, ["HomePage"] = new JsonObject { ["SchemaVersion"] = 3 },
            ["Software"] = new JsonObject { ["Geometry"] = "300,60,1100,900" }, ["Time"] = new JsonObject { ["SyncEnabled"] = false }, ["Schedule"] = new JsonObject { ["Tasks"] = new JsonArray(tasks) },
        }.ToJsonString());

        JsonArray? Tasks() => ui.Saved("Schedule", "Tasks") as JsonArray;

        void TryOut(string name)
        {
            var count = target.Log().Length;
            ui.Tap("试听配置", ControlType.Button);
            Target.Wait($"试听“{name}”有个结果", () => target.Log()[count..] is var log && (log.Contains($"播报“{name}”放完了") || log.Contains($"播报“{name}”失败")), 60);
            Report(name);
            ui.Save($"tried-{name}");
        }

        void Report(string what)
        {
            foreach (var line in target.Log().Split('\n').Where(l => l.Contains("播报“") || l.StartsWith("System.")).TakeLast(4)) Console.WriteLine($"{what}　{line.TrimEnd()}");
        }

        static int Items(AutomationElement combo) => ((ItemContainerPattern)combo.GetCurrentPattern(ItemContainerPattern.Pattern)) is var items ? Count(items) : 0;

        static int Count(ItemContainerPattern items)
        {
            var (count, last) = (0, (AutomationElement?)null);
            while (count < 50 && items.FindItemByProperty(last, null, null) is { } next) (count, last) = (count + 1, next);
            return count;
        }

        static string Selected(AutomationElement combo) => ((SelectionPattern)combo.GetCurrentPattern(SelectionPattern.Pattern)).Current.GetSelection() is [{ } one, ..] ? one.Current.Name : "";
    }
}
