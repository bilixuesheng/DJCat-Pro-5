using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using static DJCat.Probe.ShellProbe;

namespace DJCat.Probe;

/// <summary>反弹窗拦截：从提示走到开关，真的改程序文件的产品名再重启；到日子自己换名时静默的还静默，启动时的任务不跑两遍。</summary>
internal static class DisguiseProbe
{
    private const string Section = "反弹窗拦截", Honest = "电教猫 Pro", Tip = $"若「{Honest}」主页以外的窗口", Lost = "更新或重装后，反弹窗拦截需要重启一次才能恢复。";

    public static void Run(Target target, string shots)
    {
        Directory.CreateDirectory(target.Data);
        var (folder, program, updater) = (Directory.CreateTempSubdirectory().FullName, Path.Combine(target.Folder, "djcat.exe"), Path.Combine(target.Folder, "updater.exe"));
        string started = Path.Combine(folder, "启动.txt"), silent = Path.Combine(folder, "静默.txt"), original = Path.Combine(folder, "djcat.exe");
        File.Copy(program, original);
        var today = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Write(new());
        var ui = new Ui(target, shots, "disguise");
        ui.Start();

        // 提示：指给人看，不替他进去；关掉只管这一次。
        ui.Tap("设置", ControlType.RadioButton);
        Target.Wait("根页最上面有提示", () => ui.Says(Tip));
        ui.Save("tip");
        ui.Tap("前往开启反弹窗拦截", ControlType.Button);
        ui.Save("tip-pointed");
        Check("滚到露出那一行，没有替人进去", !ui.Find(Section, ControlType.Button).Current.IsOffscreen && ui.Exists("个性化"));
        ui.Scroll(0);
        var (x, y) = Ui.Center(ui.Find("CloseButton", ControlType.Button));
        Input.Move(x, y);
        Input.Nudge();
        Thread.Sleep(1500);
        ui.Save("tip-close");
        Input.Click(x, y);
        Target.Wait("提示关掉了", () => !ui.Says(Tip));
        ui.Save("no-tip");

        // 开关：取消就回到原来的样子，答应了才重启。
        ui.Go(Section);
        ui.Save("off");
        ui.Flip(Section);
        ui.Find($"开启{Section}需要重启电教猫才能生效，现在重启？");
        ui.Save("ask");
        ui.Tap("取消", ControlType.Button);
        Target.Wait("取消了开关就回去", () => ui.Toggle(Section) == ToggleState.Off);
        Check("取消了什么都没改", Saved("AntiPopupBlock") is null or "false" && Product(program) == Honest);
        ui.Flip(Section);
        Restart("立即重启");
        var first = Product(program);
        Check("换上随机的伪装名", Regex.IsMatch(first, "^[A-Za-z]+ [2-9]$") && first == Saved("DisguisedProductName") && FileVersionInfo.GetVersionInfo(program).FileDescription == first, first);
        Check("从今天起算", (Saved("AntiPopupBlock"), Saved("AntiPopupBlockRotatedOn")) == ("true", today), $"{Saved("AntiPopupBlockRotatedOn")}");
        Check("版本号和界面上的名字没变", Version(program) == Version(original) && target.Windows().Any(w => w.Title.StartsWith(Honest)), string.Join('、', target.Windows().Select(w => w.Title)));

        // 手动换名：随机的，和自己填的。
        ui.Tap("设置", ControlType.RadioButton);
        Check("开着就不用提示了", !ui.Says(Tip));
        ui.Go(Section);
        Check("写着现在的名字", ui.Exists($"每隔这么多天自动换一个随机伪装名（当前：{first}）"));
        ui.Save("auto");
        ui.Tap("手动管理");
        ui.Reveal("换一个");
        ui.Save("manual");
        ui.Tap("换一个", ControlType.Button);
        ui.Save("ask-random");
        Restart("立即重启");
        var second = Product(program);
        Check("换了另一个名字", second != first && second == Saved("DisguisedProductName"), $"{first} → {second}");
        Enter();
        ui.Go("自定义");
        ui.Type("自定义伪装名称", $" {Honest} ");
        ui.Tap("确定并重启", ControlType.Button);
        ui.Find($"名称不能为空，也不能就是「{Honest}」");
        ui.Save("custom");
        ui.Type("自定义伪装名称", " 课堂助手 3 ");
        Restart("确定并重启");
        Check("换成自己填的名字", Product(program) == "课堂助手 3", Product(program));
        QuitFromTray(target);

        // 开机静默启动时正好到了换名的日子。
        Write(JsonNode.Parse(File.ReadAllText(target.SettingsFile))!["Compatibility"]!.DeepClone().AsObject(), o => (o["AntiPopupBlockMode"], o["AntiPopupBlockRotatedOn"]) = ("auto", "2026-01-01"));
        File.Delete(started);
        File.Delete(silent);
        target.Start("--silence");
        target.Follow();
        var shown = false;
        for (var watch = Stopwatch.StartNew(); watch.Elapsed.TotalSeconds < 10; Thread.Sleep(50)) shown |= target.Windows().Count > 0;
        Check("重启回来仍然静默", !shown && !target.Process.HasExited);
        Check("自己换了名字", Product(program) is var third && third != "课堂助手 3" && third == Saved("DisguisedProductName") && Saved("AntiPopupBlockRotatedOn") == today, Product(program));
        Check("启动时和静默启动时的任务各跑一遍", (Times(started), Times(silent)) == (1, 1), $"启动时 {Times(started)} 遍，静默启动时 {Times(silent)} 遍");
        QuitFromTray(target);

        // 重装换掉了程序文件：自己写回去再重启，静默的还静默，启动时的任务也不多跑。
        File.Copy(original, program, overwrite: true);
        target.Start("--silence");
        target.Follow();
        Thread.Sleep(5000);
        Check("重装以后自己恢复", !target.Process.HasExited && target.Windows().Count == 0 && Product(program) == Saved("DisguisedProductName") && Times(silent) == 2, $"{Product(program)}，静默启动时 {Times(silent)} 遍");
        QuitFromTray(target);

        // 自己恢复不了的：说一声，点了再试。
        File.Copy(original, program, overwrite: true);
        File.Move(updater, updater + ".away");
        ui.Start();
        ui.Find(Lost);
        ui.Save("lost");
        File.Move(updater + ".away", updater);
        Restart("立即恢复");
        Check("名字恢复了", Product(program) == Saved("DisguisedProductName") && !ui.Exists(Lost), Product(program));

        // 关掉就改回来；改不了时开关不动，说明原因。
        Enter();
        ui.Flip(Section);
        ui.Save("ask-off");
        Restart("立即重启");
        Check("关掉就恢复", Product(program) == Honest && Saved("AntiPopupBlock") == "false", Product(program));
        File.Move(updater, updater + ".away");
        Enter();
        ui.Flip(Section);
        ui.Tap("立即重启", ControlType.Button);
        ui.Find("找不到 updater.exe，无法改名生效。");
        ui.Save("no-updater");
        Check("开关回到关", ui.Toggle(Section) == ToggleState.Off && Saved("AntiPopupBlock") == "false");
        File.Move(updater + ".away", updater);
        QuitFromTray(target);
        var log = target.Log();
        Check("日志里没有错误", !log.Contains("| ERROR"), log);

        void Enter()
        {
            ui.Tap("设置", ControlType.RadioButton);
            ui.Go(Section);
        }

        void Restart(string button)
        {
            ui.Tap(button, ControlType.Button);
            ui.Follow();
        }

        string? Saved(string name) => ui.Saved("Compatibility", name)?.ToString();

        static string Product(string file) => FileVersionInfo.GetVersionInfo(file).ProductName ?? "";
        static string? Version(string file) => FileVersionInfo.GetVersionInfo(file).ProductVersion;
        static int Times(string file) => File.Exists(file) ? File.ReadAllLines(file).Length : 0;

        void Write(JsonObject compatibility, Action<JsonObject>? change = null)
        {
            change?.Invoke(compatibility);
            File.WriteAllText(target.SettingsFile, new JsonObject
            {
                ["Personalization"] = new JsonObject { ["ThemeMode"] = "Light" }, ["HomePage"] = new JsonObject { ["SchemaVersion"] = 3 }, ["Compatibility"] = compatibility,
                ["Schedule"] = new JsonObject { ["HomeCardTasks"] = new JsonArray(Happens("startup", started), Happens("silent-startup", silent)) },
            }.ToJsonString());
        }

        // 照 Pro 5 存任务的写法，每跑一遍多一行。
        static JsonObject Happens(string what, string file) => new()
        {
            ["id"] = what, ["name"] = what, ["time"] = "08:00:00", ["weeks"] = new JsonArray(0, 1, 2, 3, 4, 5, 6), ["enabled"] = true, ["trigger"] = "application", ["event"] = what, ["mode"] = "custom", ["operation"] = "open", ["targetKey"] = "", ["targetTitle"] = "",
            ["actions"] = new JsonArray(new JsonObject { ["id"] = "1", ["type"] = "shell", ["command"] = $"echo done>>\"{file}\"", ["working_dir"] = "", ["wait"] = true, ["show_console"] = false }),
        };
    }
}
