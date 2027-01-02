using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Automation;
using Windows.Win32;
using Windows.Win32.UI.WindowsAndMessaging;
using static DJCat.Probe.ShellProbe;

namespace DJCat.Probe;

/// <summary>主页：横幅，点卡片执行动作，拖动排序，新建、编辑和删除卡片。</summary>
internal static class HomeProbe
{
    public static void Run(Target target, string shots)
    {
        var proof = Path.Combine(Path.GetFullPath(shots), "shell.txt");
        Directory.CreateDirectory(target.Data);
        JsonObject Card(string id, string title, string description, string icon, params JsonObject[] actions) => new()
        {
            ["id"] = id, ["title"] = title, ["description"] = description, ["icon"] = new JsonObject { ["type"] = "fluent", ["name"] = icon }, ["actions"] = new JsonArray([.. actions]),
        };
        JsonObject Shell(string id, string command) => new() { ["id"] = id, ["type"] = "shell", ["command"] = command, ["wait"] = true };
        File.WriteAllText(target.SettingsFile, new JsonObject
        {
            ["Personalization"] = new JsonObject { ["ThemeMode"] = "Light", ["ThemeColorPreset"] = "系统蓝", ["BackgroundEffect"] = "None" },
            ["Software"] = new JsonObject { ["Geometry"] = "300,60,1100,900" },
            ["HomePage"] = new JsonObject
            {
                ["SchemaVersion"] = 3,
                ["CardOrder"] = new JsonArray("全屏投送", "考试倒计时", "custom:write", "app:somewhere", "custom:fail"),
                ["CustomCards"] = new JsonArray(
                    Card("write", "写一个文件", "先写，再等两秒", "SAVE", Shell("1", $"echo done>\"{proof}\""), new() { ["id"] = "2", ["type"] = "delay", ["seconds"] = 2 }),
                    Card("fail", "会失败的卡片，标题很长很长放不下", "程序找不到，命令返回三号错误；简介也很长，长到两行都写不下，后面的就用省略号代替", "CANCEL",
                        new() { ["id"] = "1", ["type"] = "program", ["target"] = "没有这个程序.exe" }, Shell("2", "exit 3"))),
            },
        }.ToJsonString());

        var ui = new Ui(target, shots, "home");
        ui.Start();
        ui.Save("start");

        ui.Tap("写一个文件", ControlType.Button);
        Target.Wait("动作写出的文件", () => File.Exists(proof));
        ui.Tap("写一个文件", ControlType.Button);
        ui.Find("卡片正在运行");
        ui.Save("again");
        ui.Tap("取消", ControlType.Button);
        ui.Tap("会失败的卡片，标题很长很长放不下", ControlType.Button);
        ui.Find("卡片执行完成但有失败动作");
        Check("说得出失败的原因", AutomationElement.FromHandle(ui.Window).FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>().Any(e => e.Current.Name.Contains("进程退出码: 3")));
        ui.Save("failed");

        // 编辑：手指和鼠标都能拖，别处的卡片（app:）留在原位。
        ui.Tap("调整卡片顺序", ControlType.Button);
        ui.Save("editing");
        var a = Box("全屏投送");
        var b = Box("考试倒计时");
        var step = (int)(b.Left - a.Left);
        Touch.Down((int)a.Left + 60, (int)a.Bottom - 30);
        for (var i = 1; i <= 20; i++)
        {
            Thread.Sleep(15);
            Touch.Move((int)a.Left + 60 + step * i / 20, (int)a.Bottom - 30 + i);
        }
        Thread.Sleep(400);
        ui.Save("dragging");
        Touch.Up();
        Target.Wait("手指拖完的顺序存盘", () => Order() == "考试倒计时,全屏投送,custom:write,app:somewhere,custom:fail,全屏时钟,定时播报,自动任务,定时关机");
        Thread.Sleep(400);
        Check("卡片落在第二格", Math.Abs(Box("全屏投送").Left - b.Left) <= 1, $"{Box("全屏投送").Left} / {b.Left}");
        var c = Box("考试倒计时");
        Input.Move((int)c.Left + 60, (int)c.Bottom - 30);
        Input.Nudge();
        Input.Down();
        for (var i = 1; i <= 20; i++)
        {
            Thread.Sleep(15);
            Input.Move((int)c.Left + 60 + step * i / 20, (int)c.Bottom - 30);
        }
        Input.Nudge();
        Thread.Sleep(200);
        Input.Up();
        Target.Wait("鼠标拖完的顺序存盘", () => Order() == "全屏投送,考试倒计时,custom:write,app:somewhere,custom:fail,全屏时钟,定时播报,自动任务,定时关机");

        // 新建一张：Shell 动作，图标从系统的 DLL 里选。
        ui.Tap("新建主页卡片", ControlType.Button);
        ui.Tap("自定义", ControlType.MenuItem);
        ui.Type("标题", "探测卡片");
        ui.Type("简介", "由探测新建");
        ui.Save("form");
        ui.Tap("保存", ControlType.Button);
        ui.Find("至少添加一个动作");
        ui.Tap("添加动作", ControlType.Button);
        Thread.Sleep(1000);
        if (!ui.Exists("执行 Shell 命令"))
        {
            Console.WriteLine("第一下没点开：提示条刚出来，把按钮顶下去了");
            ui.Tap("添加动作", ControlType.Button);
        }
        ui.Save("action-kinds");
        ui.Tap("执行 Shell 命令", ControlType.MenuItem);
        ui.Tap("保存", ControlType.Button);
        ui.Find("请输入 Shell 命令");
        ui.Type("命令", "exit 1");
        ui.Tap("保存", ControlType.Button);
        ui.Tap("编辑动作：执行 Shell 命令", ControlType.Button);
        ui.Type("命令", "exit 0");
        ui.Save("action");
        ui.Tap("保存", ControlType.Button);
        ui.Save("form-filled");
        ui.Tap("选择图标", ControlType.Button);
        ui.Save("icons");
        ui.Pick("图标来源", "ICO / EXE / DLL");
        var (opening, before) = (System.Diagnostics.Stopwatch.StartNew(), Target.Work());
        ui.Tap("选择文件", ControlType.Button);
        ChooseFile(target, ui, Path.Combine(Environment.SystemDirectory, "shell32.dll"));
        var reading = System.Diagnostics.Stopwatch.StartNew();
        // 平时一两秒。测试机偶尔有一阵子，连系统自己的文件选择窗口都要将近十秒才出来；多等一会儿，才分得清是慢还是卡死。
        try { Target.Find(ui.Window, "图标 5", seconds: 60); }
        finally
        {
            Console.WriteLine($"读出 shell32.dll 里的图标：{reading.Elapsed.TotalSeconds:F1} 秒");
            if (opening.Elapsed.TotalSeconds > 10) Console.WriteLine($"从点开选择窗口起 {opening.Elapsed.TotalSeconds:F1} 秒，{Environment.ProcessorCount} 个核，各程序用掉的处理器时间：{Target.Busiest(before)}");
        }
        ui.Tap("图标 5");
        ui.Save("dll-icons");
        ui.Tap("选择", ControlType.Button);
        ui.Find("动作列表");
        ui.Tap("保存", ControlType.Button);
        var saved = Target.Wait("新卡片存盘", () => (ui.Saved("HomePage", "CustomCards") as JsonArray)?.FirstOrDefault(x => (string?)x?["title"] == "探测卡片"));
        var icon = Path.Combine(target.Data, "HomeCardIcons", (string?)saved["icon"]?["file"] ?? "没有");
        Check("图标存成了图片", File.Exists(icon), icon);
        Check("动作存成了命令", (string?)saved["actions"]?[0]?["type"] == "shell" && (string?)saved["actions"]?[0]?["command"] == "exit 0", saved.ToJsonString());
        ui.Save("created");

        ui.Tap("删除探测卡片", ControlType.Button);
        ui.Tap("删除", ControlType.Button);
        Target.Wait("卡片删掉", () => !ui.Exists("探测卡片"));
        Target.Wait("图标文件删掉", () => !File.Exists(icon));

        // Default Home Card 移除后能加回来。
        ui.Tap("删除全屏投送", ControlType.Button);
        Target.Wait("卡片移除", () => !ui.Exists("全屏投送"));
        ui.Tap("新建主页卡片", ControlType.Button);
        ui.Tap("默认", ControlType.MenuItem);
        ui.Tap("全屏投送", ControlType.MenuItem);
        ui.Find("删除全屏投送");
        ui.Tap("完成调整", ControlType.Button);
        ui.Tap("全屏投送", ControlType.Button);
        ui.Find("ContentInput");
        ui.Tap("返回", ControlType.Button);
        ui.Find("常用功能");

        // 横幅设置当场生效。
        ui.Tap("设置", ControlType.RadioButton);
        ui.Tap("个性化", ControlType.Button);
        ui.Tap("主页横幅", ControlType.Button);
        ui.Pick("主页图片来源", "预设: 罗小黑（2）");
        Target.Wait("换预设图时一起换缩放", () => ((string?)ui.Saved("Banner", "BannerScaleMode"))?.Contains('下') == true);
        ((RangeValuePattern)ui.Find("主页横幅亮度", ControlType.Slider).GetCurrentPattern(RangeValuePattern.Pattern)).SetValue(50);
        ui.Save("banner-settings");
        ui.Tap("主页", ControlType.RadioButton);
        ui.Save("banner-dim");

        // 竖着拍的照片，像素是横着存的：上半红、下半蓝，按拍摄方向转过来是左蓝右红。
        var photo = Path.Combine(target.Data, "照片.jpg");
        using (var picture = new System.Drawing.Bitmap(800, 1200))
        {
            using (var g = System.Drawing.Graphics.FromImage(picture))
            {
                g.FillRectangle(System.Drawing.Brushes.Red, 0, 0, 800, 600);
                g.FillRectangle(System.Drawing.Brushes.Blue, 0, 600, 800, 600);
            }
            var orientation = (System.Drawing.Imaging.PropertyItem)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(System.Drawing.Imaging.PropertyItem));
            (orientation.Id, orientation.Type, orientation.Len, orientation.Value) = (0x112, 3, 2, [6, 0]);
            picture.SetPropertyItem(orientation);
            picture.Save(photo, System.Drawing.Imaging.ImageFormat.Jpeg);
        }
        ui.Tap("设置", ControlType.RadioButton);
        ui.Pick("主页图片来源", "自定义");
        ui.Tap("选择图片", ControlType.Button);
        ChooseFile(target, ui, photo);
        Target.Wait("存下图片", () => (string?)ui.Saved("Banner", "BannerImagePath") == photo);
        ui.Tap("主页", ControlType.RadioButton);
        ui.Save("banner-photo");
        var screen = Screen.Capture();
        Check("竖拍的照片摆正了", screen[700, 170] is var left && left.B > left.R + 40 && screen[1200, 170] is var right && right.R > right.B + 40, $"{screen[700, 170]} {screen[1200, 170]}");
        QuitFromTray(target);
        var log = target.Log();
        Check("日志里没有错误", !log.Contains("| ERROR"), log);

        System.Windows.Rect Box(string card) => ui.Find(card, ControlType.Button).Current.BoundingRectangle;

        string Order() => ui.Saved("HomePage", "CardOrder") is JsonArray order ? string.Join(',', order.Select(k => (string?)k)) : "";
    }

    /// <summary>在系统的文件选择窗口里填路径，按回车。</summary>
    internal static void ChooseFile(Target target, Ui ui, string path)
    {
        var dialog = Target.Wait("文件选择窗口", () => AutomationElement.RootElement.FindFirst(TreeScope.Children, new AndCondition(
                new PropertyCondition(AutomationElement.ProcessIdProperty, target.Process.Id), new PropertyCondition(AutomationElement.ClassNameProperty, "#32770")))
            ?? AutomationElement.FromHandle(ui.Window).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ClassNameProperty, "#32770")));
        ui.Save("file-dialog");
        var name = Target.Wait("文件名输入框", () => dialog.FindFirst(TreeScope.Descendants, new AndCondition(new PropertyCondition(AutomationElement.AutomationIdProperty, "1148"), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit))));
        ((ValuePattern)name.GetCurrentPattern(ValuePattern.Pattern)).SetValue(path);
        PInvoke.PostMessage(new(new nint(dialog.Current.NativeWindowHandle)), PInvoke.WM_COMMAND, 1, 0);
    }
}
