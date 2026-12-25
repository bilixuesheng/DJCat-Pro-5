using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Automation;
using DJCat.Core.Home;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using static DJCat.Probe.ShellProbe;

namespace DJCat.Probe;

/// <summary>字体当场换到全部控件上，重启以后一模一样；设置搜索找得到卡片；预览跟着设置变。</summary>
internal static class FontsProbe
{
    private static readonly string[] Pages = ["主页", "考试倒计时", "定时播报", "设置", "字体"];

    public static void Run(Target target, string shots)
    {
        Directory.CreateDirectory(target.Data);
        File.WriteAllText(target.SettingsFile, new JsonObject
        {
            ["Personalization"] = new JsonObject { ["ThemeMode"] = "Light", ["ThemeColorPreset"] = "系统蓝", ["BackgroundEffect"] = "None" },
            ["HomePage"] = new JsonObject { ["SchemaVersion"] = 3 }, ["Software"] = new JsonObject { ["Geometry"] = "300,60,1100,900" },
        }.ToJsonString());
        var ui = new Ui(target, shots, "fonts");
        ui.Start();
        var before = Visit("before"); // 每一页都先开过，换字体时它们已经建好了
        for (var i = 0; i < 4; i++) // 反复打开，预览里的横幅曾经偶尔没画出来
        {
            ui.Tap("设置", ControlType.Button);
            Thread.Sleep(500);
            ui.Tap("个性化", ControlType.Button);
            ui.Tap("字体", ControlType.Button);
            WaitForBanner();
        }

        Pick("字体", "宋体");
        Target.Wait("存盘", () => (string?)ui.Saved("Personalization", "AppFont") == "宋体");
        Compare("宋体", before);

        ui.Pick("字体模式", "中西文分开");
        Check("统一用的那一项藏起来，换成两项", !ui.Exists("选择字体") && ui.Exists("选择西文字体") && ui.Exists("选择中文字体"));
        Pick("西文字体", "Courier New");
        Target.Wait("存盘", () => (string?)ui.Saved("Personalization", "LatinFont") == "Courier New" && (string?)ui.Saved("Personalization", "AppFont") == "宋体");
        Compare("西文", before);
        var menu = TrayProbe.Open(target);
        Thread.Sleep(400);
        ui.Save("tray");
        Input.Key(VIRTUAL_KEY.VK_ESCAPE);
        Target.Wait("菜单收起来", () => target.Windows().All(w => w.Handle != menu));
        ui.Bring();

        // 搜索：没有的、只有一处的、几处重名的、直接按回车。
        Search("没有这一项");
        ui.Find("无匹配项");
        Search("开机");
        ui.Save("suggestions");
        ui.Tap("开机启动", ControlType.ListItem);
        Thread.Sleep(500);
        ui.Save("revealed");
        var card = ui.Find("开机启动", ControlType.Button);
        var window = target.Windows().First(w => w.Handle == ui.Window).Rect;
        Check("滚到看得见的地方", !card.Current.IsOffscreen && Ui.Center(card).Y < window.bottom - 20 && Ui.Center(card).Y > window.top + 60);
        Check("搜索框清空", ((ValuePattern)ui.Find("TextBox", ControlType.Edit).GetCurrentPattern(ValuePattern.Pattern)).Current.Value.Length == 0);
        Search("背景类型");
        ui.Tap("全屏时钟 › 背景 › 背景类型", ControlType.ListItem);
        Thread.Sleep(800);
        ui.Pick("背景类型", "纯色");
        Thread.Sleep(500);
        ui.Save("clock-background");
        Search("自定义窗口");
        Input.Key(VIRTUAL_KEY.VK_RETURN);
        ui.Type("自定义窗口标题", "预览标题");
        Thread.Sleep(600);
        ui.Save("appearance");

        // 图标除了 GitHub 的标志，全是 Windows 自带的字形：Win11 一款字体，Win10 一款。
        var installed = System.Windows.Media.Fonts.SystemFontFamilies.Where(f => f.Source is "Segoe Fluent Icons" or "Segoe MDL2 Assets").ToList();
        foreach (var family in installed)
        {
            family.GetTypefaces().First().TryGetGlyphTypeface(out var face);
            var missing = IconLibrary.Names.Where(n => n != IconLibrary.GitHub && !face.CharacterToGlyphMap.ContainsKey(IconLibrary.Glyph(n)[0])).ToList();
            Check($"{family.Source} 里图标都有", missing.Count == 0, string.Join("、", missing));
        }
        Check("有系统的图标字体", installed.Count > 0);

        QuitFromTray(target);
        var log = target.Log();
        Check("日志里没有错误", !log.Contains("| ERROR"), log);

        void Search(string keyword)
        {
            var (x, y) = Ui.Center(ui.Find("TextBox", ControlType.Edit));
            Touch.Tap(x, y);
            Thread.Sleep(300);
            ui.Type("TextBox", keyword);
            Thread.Sleep(600);
        }

        // 人在「字体」这一级。
        void Pick(string slot, string font)
        {
            ui.Tap($"选择{slot}", ControlType.Button);
            ui.Find("SearchBox", ControlType.Edit);
            Thread.Sleep(1500);
            ui.Save($"list-{slot}");
            ui.Type("SearchBox", font);
            Thread.Sleep(600);
            ui.Tap(font, ControlType.ListItem);
            Thread.Sleep(300);
            ui.Save($"pick-{slot}");
            ui.Tap("选择", ControlType.Button);
            Thread.Sleep(800);
        }

        // 当场换的，和用这款字体重新打开的，应当看不出差别。
        void Compare(string name, Dictionary<string, Shot> old)
        {
            var live = Visit($"{name}-live");
            QuitFromTray(target);
            ui.Start();
            var fresh = Visit($"{name}-fresh");
            foreach (var page in Pages)
            {
                Check($"{name}：{page}真的换了", Differences(live[page], old[page]) > 500);
                var count = Differences(live[page], fresh[page]);
                Check($"{name}：{page}和重新打开的一样", count < 10, $"{count} 个像素不同"); // 切页动画停下的位置差一丝，笔画边上会有一两个点不同；漏换一行字至少差几十个
            }
        }

        // 走一遍，停在最后的「字体」上。
        // 预览里的横幅要解码，机器忙时会晚一点出来。
        void WaitForBanner()
        {
            var clock = Stopwatch.StartNew();
            Target.Wait("预览里有横幅", () =>
            {
                var rect = target.Windows().First(w => w.Handle == ui.Window).Rect;
                return Screen.Capture()[(rect.left + rect.right) / 2, rect.top + 170] is var color && color.G > color.R + 20;
            });
            Console.WriteLine($"预览里的横幅：{clock.ElapsedMilliseconds} ms");
        }

        Dictionary<string, Shot> Visit(string name)
        {
            Dictionary<string, Shot> seen = [];
            foreach (var page in Pages)
            {
                if (page is "考试倒计时" or "定时播报") ui.Tap("主页", ControlType.RadioButton);
                if (page == "字体") ui.Tap("个性化", ControlType.Button);
                ui.Tap(page, page is "主页" or "设置" ? ControlType.RadioButton : ControlType.Button);
                Thread.Sleep(600);
                if (page == "设置" && ui.Exists("字体模式")) ui.Tap("设置", ControlType.Button); // 停在下面几级时，点面包屑回到最上面
                if (page == "字体") WaitForBanner();
                Thread.Sleep(900);
                var rect = target.Windows().First(w => w.Handle == ui.Window).Rect;
                seen[page] = Screen.Capture().Crop(rect.left + 8, rect.top + 1, rect.right - 8, rect.bottom - 8);
                seen[page].Save(Path.Combine(shots, $"fonts-{name}-{page}.png"));
            }
            return seen;
        }
    }

    private static int Differences(Shot a, Shot b)
    {
        if ((a.Width, a.Height) != (b.Width, b.Height)) return int.MaxValue;
        var count = 0;
        for (var i = 0; i < a.Pixels.Length; i += 4)
            for (var c = 0; c < 3; c++)
                if (Math.Abs(a.Pixels[i + c] - b.Pixels[i + c]) > 3) // 圆角边上每次画出来会差一两个色阶
                {
                    count++;
                    break;
                }
        return count;
    }
}
