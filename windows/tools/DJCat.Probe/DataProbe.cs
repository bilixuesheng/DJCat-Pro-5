using System.IO;
using System.Windows.Automation;
using Microsoft.Win32;
using static DJCat.Probe.ShellProbe;

namespace DJCat.Probe;

/// <summary>设置 › 应用（开机启动、缓存、存储模式）、关于和特别鸣谢，以及主窗口藏起来以后交还内存。</summary>
internal static class DataProbe
{
    private const string RunKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run";

    public static void Run(Target target, string shots)
    {
        Environment.SetEnvironmentVariable("DJCAT_RELEASE_SECONDS", "3"); // 藏进托盘三秒就交还内存
        var user = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DJCatPro");
        string oldLog = Path.Combine(target.Data, "Log", "djcatpro日志_2020-01-01.log"), legacy = Path.Combine(target.Folder, "Log", "djcatpro日志_2020-01-02.log"), image = Path.Combine(target.Data, "AppStoreCache", "a.png"), kept = Path.Combine(target.Data, "粘贴图片", "a.png");
        foreach (var path in (string[])[oldLog, legacy, image, kept])
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, new byte[300_000]);
            if (path.EndsWith(".log")) File.SetLastWriteTimeUtc(path, new(2020, 1, 1));
        }
        File.WriteAllText(target.SettingsFile, $$$"""{"Personalization": {"ThemeMode": "Light", "ThemeColorPreset": "系统蓝"}, "HomePage": {"SchemaVersion": 3}, "Software": {"Geometry": "300,60,1100,900"}, "Banner": {"BannerImagePath": {{{System.Text.Json.JsonSerializer.Serialize(kept)}}} }, "Broadcast": {"LastBroadcast": {"title": "旧", "content": "![](粘贴图片/a.png)", "isMarkdown": true, "active": false} } }""");
        var ui = new Ui(target, shots, "data");
        ui.Start();

        ui.Tap("特别鸣谢");
        ui.Save("credits");
        Check("鸣谢里有 Pro 6 的组件", ui.Exists("Markdig") && ui.Exists("晓游ChR"));
        ui.Tap("设置");
        ui.Tap("个性化", ControlType.Button);
        ui.Tap("外观", ControlType.Button);
        Flip("显示特别鸣谢入口");
        Target.Wait("鸣谢入口收起", () => !ui.Exists("特别鸣谢"));
        ui.Tap("设置", ControlType.Button); // 面包屑
        Thread.Sleep(400);
        ui.Scroll(100);
        ui.Tap("关于", ControlType.Button);
        ui.Save("about");
        ui.Tap("设置", ControlType.Button);
        Thread.Sleep(400);
        ui.Tap("应用", ControlType.Button);
        ui.Save("software");

        Flip("开机启动");
        Check("开机启动写进注册表", Registry.GetValue(RunKey, "DJCatPro5", null) is string command && command.EndsWith("djcat.exe\" --silence", StringComparison.OrdinalIgnoreCase), $"{Registry.GetValue(RunKey, "DJCatPro5", null)}");
        Flip("开机启动");
        Check("关掉就删掉", Registry.GetValue(RunKey, "DJCatPro5", null) is null);

        Check("过期的日志启动时就清了，旧位置的搬进来", !File.Exists(oldLog) && !File.Exists(legacy));
        Check("缓存大小是那张图片", ui.Exists("293.0 KB"));
        ui.Tap("清除缓存", ControlType.Button);
        Thread.Sleep(600);
        ui.Save("clear");
        ui.Tap("清除", ControlType.Button);
        ui.Find("0 B");
        ui.Save("cleared");
        Check("只清缓存，不碰粘贴的图片", !File.Exists(image) && File.Exists(kept));

        // 藏起来以后主窗口整个关掉，再打开是新建的；每次开着时做一件不同的事，放不掉时好认出是哪一件留下的。
        // 反复几次内存不越攒越多，前几次运行时自己还在涨，从第四次算起。
        Action[] doings =
        [
            () => { },
            () => Section("应用"),
            () => Section("个性化", "外观"),
            () => { Section("个性化", "外观"); Flip("显示特别鸣谢入口"); ui.Tap("特别鸣谢"); },
            () => { Section("应用"); ui.Tap("切换到安装版", ControlType.Button); ui.Tap("取消", ControlType.Button); },
            () => ui.Tap("全屏投送", ControlType.Button),
            () => ui.Tap("考试倒计时", ControlType.Button),
            () => Section("应用"),
        ];
        List<long> memory = [];
        for (var i = 0; ; i++)
        {
            var count = Trims();
            Input.Click(Right() - 20, Top() + 20); // 右上角的关闭
            Target.Wait("藏进托盘", () => target.MainWindow() == 0);
            Target.Wait("交还内存", () => Trims() > count, 20);
            target.Process.Refresh();
            memory.Add(target.Process.PrivateMemorySize64 >> 20);
            Console.WriteLine(target.Log().Split('\n').Last(line => line.Contains("交还内存")).TrimEnd());
            ui.Reopen();
            if (i == doings.Length) break;
            doings[i]();
            Thread.Sleep(500);
        }
        ui.Save("reopened");
        Check("反复开关不涨内存", memory[^1] < memory[0] + 12, string.Join(" ", memory));
        Check("关掉的窗口和页面都放掉了", !target.Log().Contains("没放掉"));

        Directory.CreateDirectory(user); // 以前当安装版用过
        File.WriteAllText(Path.Combine(user, "旧的"), "");
        Section("应用");
        Switch("切换到安装版");
        Check("数据搬进用户目录", File.Exists(Path.Combine(user, "UserConfig.json")) && File.Exists(Path.Combine(user, "粘贴图片", "a.png")) && !Directory.Exists(target.Data) && Directory.Exists(target.Data + ".bak"));
        Check("以前的数据让到旁边，不混在一起", !File.Exists(Path.Combine(user, "旧的")) && File.Exists(Path.Combine(user + ".bak", "旧的")));
        Check("设置里的路径跟着换", (string?)System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(user, "UserConfig.json")))!["Banner"]!["BannerImagePath"] == Path.Combine(user, "粘贴图片", "a.png"));
        Section("应用");
        ui.Save("installed");

        // 数据多到要抄一会儿：出系统的进度窗口，能取消，取消了还是原来那样。
        var large = Path.Combine(user, "大文件");
        using (var file = File.Create(large)) file.SetLength(6L << 30);
        Ask("切换到便携版");
        var progress = Target.Wait("进度窗口", () => target.Windows().FirstOrDefault(w => w.Title == "电教猫 Pro 6" && w.Handle != ui.Window).Handle, 30);
        ui.Save("switching");
        ((InvokePattern)Target.Find(progress, "取消", ControlType.Button).GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        ui.Follow();
        Check("取消了就还在用户目录", !Directory.Exists(target.Data) && !Directory.Exists(target.Data + ".migrating") && File.Exists(large));
        File.Delete(large);

        Section("应用");
        Switch("切换到便携版");
        Check("数据搬回程序旁边", File.Exists(target.SettingsFile));
        Check("再打开还是好的", ui.Exists("主页"));
        var log = target.Log();
        Check("日志里没有错误", !log.Contains("| ERROR"), log);

        void Section(params string[] route)
        {
            ui.Tap("设置", ControlType.RadioButton);
            foreach (var name in route) ui.Tap(name, ControlType.Button);
        }

        void Flip(string name)
        {
            ((TogglePattern)ui.Find(name, ControlType.Button).GetCurrentPattern(TogglePattern.Pattern)).Toggle();
            Thread.Sleep(500);
        }

        void Ask(string button)
        {
            ui.Tap(button, ControlType.Button);
            ui.Find("切换", ControlType.Button);
            ui.Save("switch-ask");
            ui.Tap("切换", ControlType.Button);
        }

        void Switch(string button)
        {
            Ask(button);
            ui.Follow();
            ui.Find($"已{button}");
            ui.Save("switched");
        }

        int Trims() => target.Log().Split("交还内存").Length - 1;
        int Right() => target.Windows().First(w => w.Handle == ui.Window).Rect.right;
        int Top() => target.Windows().First(w => w.Handle == ui.Window).Rect.top;
    }
}
