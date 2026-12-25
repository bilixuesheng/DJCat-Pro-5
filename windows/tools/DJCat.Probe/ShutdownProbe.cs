using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Automation;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using static DJCat.Probe.ShellProbe;

namespace DJCat.Probe;

/// <summary>定时关机：提醒盖住全部、等一分钟再问、跳过、没人点就关、直接关。关机程序换成一个只记账的，不会真的关掉。</summary>
internal static class ShutdownProbe
{
    public static void Run(Target target, string shots)
    {
        Directory.CreateDirectory(target.Data);
        var folder = Directory.CreateTempSubdirectory().FullName;
        string fake = Path.Combine(folder, "fake-shutdown.exe"), record = Path.Combine(folder, "record.txt");
        StoreServer.Compile(fake, $$"""
            class Fake { static void Main(string[] args) { System.IO.File.AppendAllText(@"{{record}}", string.Join(" ", args) + ";"); } }
            """);
        Environment.SetEnvironmentVariable("DJCAT_SHUTDOWN", fake);

        var due = DateTime.Today.AddSeconds((int)DateTime.Now.TimeOfDay.TotalSeconds + 14);
        File.WriteAllText(target.SettingsFile, new JsonObject
        {
            ["Personalization"] = new JsonObject { ["ThemeMode"] = "Light", ["ThemeColorPreset"] = "系统蓝" }, ["HomePage"] = new JsonObject { ["SchemaVersion"] = 3 },
            ["Software"] = new JsonObject { ["Geometry"] = "300,60,1100,900" }, ["Time"] = new JsonObject { ["SyncEnabled"] = false },
            ["Schedule"] = new JsonObject
            {
                ["ShutdownTasks"] = new JsonArray(
                    Task("放学", due, o => o["promptMessage"] = "请检查门窗和投影，离开前关灯。"),
                    Task("没人点", due.AddSeconds(100), o => (o["allowSkip"], o["waitSeconds"]) = (false, 5)),
                    Task("直接关", due.AddSeconds(115), o => o["notify"] = false)),
            },
        }.ToJsonString());

        // 开着全屏时钟：提醒要盖在它上面。
        var ui = new Ui(target, shots, "shutdown");
        ui.Start();
        ui.Tap("全屏时钟", ControlType.Button);
        Target.Wait("时钟", () => target.Windows().Any(w => w.Title == "全屏时钟"));
        var prompt = Prompt("到点提醒");
        Check("准点", (DateTime.Now - due).TotalSeconds is > -0.1 and < 3, $"差 {(DateTime.Now - due).TotalSeconds:F2} 秒");
        var cover = target.Windows().First(w => w.Handle == prompt).Rect;
        Check("盖住整个屏幕", cover.Width == Screen.Width && cover.Height == Screen.Height, $"{cover.Width}×{cover.Height}");
        Thread.Sleep(600);
        ui.Save("prompt");
        var (x, y) = Ui.Center(Target.Find(prompt, "立即关机", ControlType.Button));
        Check("在最上面", Desk.At(x, y) == prompt);
        var (first, whole) = (Remaining(prompt), (DateTime.Now - due).TotalSeconds + Remaining(prompt)); // 机器慢的时候，看到它已经过了好几秒
        Thread.Sleep(2000);
        Check("一秒一秒地数", first - Remaining(prompt) is 1 or 2 or 3 && whole is > 28 and < 32, $"{first} → {Remaining(prompt)}，一共 {whole:F1} 秒");
        Check("按钮和 Pro 5 一样", string.Join(" ", Ui.Buttons(prompt)) == "立即关机 等我 1 分钟 本次不关机", string.Join(" ", Ui.Buttons(prompt)));
        Click(prompt, "等我 1 分钟");
        Target.Wait("提醒收起来", () => Opened() == 0);
        var waiting = DateTime.Now;

        // 等着的一分钟里：页面、新建、改。
        Click(target.Windows().First(w => w.Title == "全屏时钟").Handle, "关闭");
        TimersProbe.Confirm(target, "关闭");
        Target.Wait("回到主窗口", target.MainWindow);
        Thread.Sleep(600);
        ui.Tap("主页", ControlType.RadioButton);
        ui.Tap("定时关机", ControlType.Button);
        ui.Find($"关机时间：{due:HH:mm:ss}");
        ui.Save("list");
        ui.Tap("添加关机任务", ControlType.Button);
        Thread.Sleep(500);
        ui.Save("new");
        ui.Type("任务名称", "晚自习");
        ui.Scroll(100);
        ui.Save("new-prompt");
        ui.Tap("提示关机", ControlType.Button);
        Thread.Sleep(300);
        Check("不提醒就不问提醒的事", !ui.Exists("提示大标题") && !ui.Exists("等待操作时间") && !ui.Exists("本次不关机"));
        ui.Tap("添加", ControlType.Button);
        Target.Wait("新任务存进设置，排在最前", () => ui.Saved("Schedule", "ShutdownTasks") is JsonArray { Count: 4 } all && (string?)all[0]!["name"] == "晚自习" && (bool?)all[0]!["notify"] == false && (int?)all[0]!["waitSeconds"] == 30);

        prompt = Prompt("一分钟后再提醒", 70);
        Check("正好一分钟", (DateTime.Now - waiting).TotalSeconds is > 58 and < 64, $"{(DateTime.Now - waiting).TotalSeconds:F1} 秒");
        Thread.Sleep(600);
        ui.Save("prompt-again");
        Click(prompt, "本次不关机");
        Target.Wait("提醒收起来", () => Opened() == 0);
        Check("一次也没关", !File.Exists(record));

        prompt = Prompt("另一条到点", 60);
        Thread.Sleep(600);
        Check("不能跳过的没有那个按钮", string.Join(" ", Ui.Buttons(prompt)) == "立即关机 等我 1 分钟", string.Join(" ", Ui.Buttons(prompt)));
        ui.Save("prompt-strict");
        Target.Wait("没人点就关机", () => Record() == "/s /t 0;", 10);
        Target.Wait("直接关机", () => Record() == "/s /t 0;/s /t 0;", 30);
        Check("直接关机不提醒", Opened() == 0);

        // 深色，按 Esc 等于再等一分钟。
        target.Process.Kill();
        target.Process.WaitForExit();
        due = DateTime.Today.AddSeconds((int)DateTime.Now.TimeOfDay.TotalSeconds + 12);
        File.WriteAllText(target.SettingsFile, new JsonObject
        {
            ["Personalization"] = new JsonObject { ["ThemeMode"] = "Dark", ["ThemeColorPreset"] = "系统蓝" }, ["Time"] = new JsonObject { ["SyncEnabled"] = false }, ["Schedule"] = new JsonObject { ["ShutdownTasks"] = new JsonArray(Task("放学", due, _ => { })) },
        }.ToJsonString());
        target.Start("--silence");
        prompt = Prompt("主窗口没开过也提醒", 40);
        Thread.Sleep(600);
        ui.Save("prompt-dark");
        Target.Find(prompt, "等我 1 分钟", ControlType.Button).SetFocus();
        Input.Key(VIRTUAL_KEY.VK_ESCAPE);
        Target.Wait("按 Esc 收起来", () => Opened() == 0);
        QuitFromTray(target); // 等着的也能退出
        var log = target.Log();
        Check("日志里没有错误", !log.Contains("| ERROR"), log);

        nint Opened() => target.Windows().FirstOrDefault(w => w.Title == "定时关机").Handle;

        nint Prompt(string what, double seconds = 30) => Target.Wait(what, Opened, seconds);

        string Record() => File.Exists(record) ? File.ReadAllText(record) : "";

        static int Remaining(nint window)
        {
            var text = AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)).Cast<AutomationElement>().Select(t => t.Current.Name).First(n => n.EndsWith(" 秒后将自动关机"));
            return int.Parse(text.Split(' ')[0], CultureInfo.InvariantCulture);
        }

        static void Click(nint window, string button)
        {
            var (x, y) = Ui.Center(Target.Find(window, button, ControlType.Button));
            Touch.Tap(x, y);
        }

        // 照 Pro 5 存任务的写法。
        static JsonObject Task(string name, DateTime time, Action<JsonObject> fill)
        {
            var o = new JsonObject
            {
                ["name"] = name, ["time"] = time.ToString("HH:mm:ss", CultureInfo.InvariantCulture), ["weeks"] = new JsonArray(0, 1, 2, 3, 4, 5, 6), ["notify"] = true, ["promptTitle"] = "Windows 即将关闭你的计算机",
                ["promptMessage"] = "若还有未进行的操作，可选择“等我1分钟”，则该弹窗1分钟后将再次提醒。", ["allowSkip"] = true, ["waitSeconds"] = 30, ["enabled"] = true,
            };
            fill(o);
            return o;
        }
    }
}
