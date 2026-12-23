using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static DJCat.Probe.ShellProbe;

namespace DJCat.Probe;

/// <summary>投送编辑器和 Markdown 正文：导入、图片、切换样子、回去编辑、意外退出后恢复。</summary>
internal static class ProjectionProbe
{
    private static readonly (byte R, byte G, byte B) Small = (200, 30, 180), Wide = (30, 150, 70); // 壁纸里没有的颜色

    public static void Run(Target target, string shots)
    {
        var wide = Path.Combine(target.Data, "宽 图.png");
        Directory.CreateDirectory(Path.Combine(target.Data, "粘贴图片"));
        Paint(wide, 3000, 500, Wide);
        Configure(target, new() { ["ThemeMode"] = "Light", ["ThemeColorPreset"] = "系统蓝" }, new() { ["MarkdownEnabled"] = true, ["RestoreAtStartup"] = true, ["ConfirmBeforeClose"] = false });
        var content = $"""
            ![小图](粘贴图片/小图.png)
            ![]({wide})
            ![没有这张](粘贴图片/没有.png) ![共享](\\server\share\a.png)
            # 一级标题 `代码`
            **加粗**、*斜体*、~~删除线~~、`行内代码 x = 1`，[链接](https://example.com)，**⚠️ 请值日人员打扫**
            单个换行就换行
            - 语文：练习册第 12 页，这一条很长很长很长很长很长很长很长很长很长很长很长很长很长很长很长，长到要换行
              - 第二层
            - [x] 做完了
            - [ ] 没做完

            9. 第九题
            10. 第十题

            | 科目 | 作业 | 页数 |
            |:--|:-:|--:|
            | 语文 | 练习册，后面还有一大段写不下要换行的说明，说明说明说明说明说明说明说明说明说明说明说明说明说明说明说明说明说明说明说明说明说明说明说明 | 12 |
            | 数学 | **订正** | 3 |

            ---
            > 普通引用

            > [!WARNING]
            > 明天考试

            ```python
            def f(x):
                # 注释
                return "字" + str(x * 2)
            ```
            ## 二级标题
            ### 三级标题
            最后一行
            """.ReplaceLineEndings("\n");

        var ui = new Ui(target, shots, "projection");
        ui.Start();
        Paint(Path.Combine(target.Data, "粘贴图片", "小图.png"), 300, 200, Small); // 启动时会清掉没有投送用着的，所以现在才放
        ui.Tap("全屏投送", ControlType.Button);
        ui.Tap("导入");
        ui.Tap("中午作业模板");
        Thread.Sleep(400);
        Check("导入模板", Text(ui, "TitleInput") == "今日中午作业" && Text(ui, "ContentInput").StartsWith("**【数学】**\n- \n---"), Text(ui, "ContentInput"));
        ui.Tap("导入");
        ui.Save("import");
        Check("没投送过时不能导入上次的", !ui.Find("上次投送内容").Current.IsEnabled);
        Input.Key(global::Windows.Win32.UI.Input.KeyboardAndMouse.VIRTUAL_KEY.VK_ESCAPE);

        ui.Tap("返回");
        ui.Find("您还有内容未投送，是否退出？");
        ui.Save("leave");
        ui.Tap("取消");
        ui.Type("TitleInput", "今日作业");
        ui.Type("ContentInput", content);
        ui.Save("editor");
        ui.Tap("ProjectButton");
        var window = Target.Wait("投送窗口", () => target.Windows().FirstOrDefault(w => w.Title == "投送").Handle);
        Target.Wait("图片显示出来", () => Screen.Capture() is var now && Box(now, Small).Width > 0 && Box(now, Wide).Width > 0);
        var full = Shot("full");
        Check("小图按原大显示", Box(full, Small) is { Width: 300, Height: 200 }, $"{Box(full, Small)}");
        Check("宽图缩到正文那么宽", Box(full, Wide) is { Width: > 1780 and < 1850 } w && Math.Abs(w.Height - w.Width / 6.0) < 2, $"{Box(full, Wide)}");
        Check("说得出图片为什么没显示", Names(window).Any(n => n.Contains("找不到图片：没有这张")) && Names(window).Any(n => n.Contains("不支持的图片地址：共享")), string.Join("|", Names(window)));

        Press("窗口化");
        var windowed = Shot("windowed");
        Check("窗口化后图片跟着变窄", Box(windowed, Small).Width == 300 && Box(windowed, Wide) is { Width: > 800 and < 900 }, $"{Box(windowed, Small)} {Box(windowed, Wide)}");
        Press("全屏");
        for (var i = 1; i <= 4; i++)
        {
            Touch.Drag(600, 850, 600, 250);
            Thread.Sleep(500);
            Shot($"scrolled-{i}");
        }
        Press("编辑");
        Target.Wait("回到主窗口", target.MainWindow);
        Check("编辑器里还是刚才的内容", Text(ui, "ContentInput") == content && Text(ui, "TitleInput") == "今日作业", Text(ui, "ContentInput"));
        Check("回去编辑就不算投送着", Active(ui) == false);

        ui.Tap("ProjectButton");
        Target.Wait("又投送了", () => target.Windows().Any(w => w.Title == "投送"));
        Target.Wait("投送一开始就存盘", () => Active(ui) == true);
        Thread.Sleep(500);
        target.Process.Kill(); // 像断电那样没了
        target.Process.WaitForExit();
        Configure(target, new() { ["ThemeMode"] = "Dark" }, []);
        target.Start();
        window = Target.Wait("恢复的投送", () => target.Windows().FirstOrDefault(w => w.Title == "投送").Handle, 30);
        Target.Wait("图片显示出来", () => Screen.Capture() is var now && Box(now, Small).Width > 0 && Box(now, Wide).Width > 0);
        Shot("restored");
        Check("恢复时主窗口不出来", target.MainWindow() == 0);
        for (var i = 1; i <= 3; i++)
        {
            Touch.Drag(600, 900, 600, 200);
            Thread.Sleep(500);
            Shot($"dark-{i}");
        }
        Press("关闭");
        Target.Wait("投送关掉", () => target.Windows().All(w => w.Title != "投送"));
        Target.Wait("回到主窗口", target.MainWindow);
        Target.Wait("关掉就不算投送着", () => Active(ui) == false);
        target.Process.Kill();
        target.Process.WaitForExit();
        ui.Start();
        Check("用户关掉的不再恢复", target.Windows().All(w => w.Title != "投送"));
        ui.Tap("全屏投送", ControlType.Button);
        Check("标题还在，正文清空了", Text(ui, "TitleInput") == "今日作业" && Text(ui, "ContentInput") == "");
        ui.Tap("导入");
        ui.Tap("上次投送内容");
        Thread.Sleep(400);
        Check("导入上次投送内容", Text(ui, "ContentInput") == content);
        var log = target.Log();
        Check("日志里没有错误", !log.Contains("| ERROR"), log);

        Shot Shot(string name)
        {
            Thread.Sleep(700);
            var shot = Screen.Capture();
            shot.Save(Path.Combine(shots, $"projection-{name}.png"));
            return shot;
        }

        void Press(string name)
        {
            var (x, y) = Ui.Center(Target.Find(window, name, ControlType.Button));
            Input.Click(x, y);
            Thread.Sleep(600);
        }
    }

    private static bool? Active(Ui ui) => (bool?)ui.Saved("Broadcast", "LastBroadcast")?["active"];

    internal static string Text(Ui ui, string box) => ((ValuePattern)ui.Find(box, ControlType.Edit).GetCurrentPattern(ValuePattern.Pattern)).Current.Value.ReplaceLineEndings("\n");

    private static IEnumerable<string> Names(nint window) => AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>().Select(e => e.Current.Name).ToList();

    /// <summary>改设置文件里的几项，别的留着。</summary>
    private static void Configure(Target target, JsonObject personalization, JsonObject broadcast)
    {
        var root = File.Exists(target.SettingsFile) ? JsonNode.Parse(File.ReadAllText(target.SettingsFile))!.AsObject() : new JsonObject { ["HomePage"] = new JsonObject { ["SchemaVersion"] = 3 }, ["Software"] = new JsonObject { ["Geometry"] = "300,60,1100,900" } };
        foreach (var (group, values) in (ReadOnlySpan<(string, JsonObject)>)[("Personalization", personalization), ("Broadcast", broadcast)])
        {
            if (root[group] is not JsonObject section) root[group] = section = [];
            foreach (var (name, value) in values) section[name] = value?.DeepClone();
        }
        File.WriteAllText(target.SettingsFile, root.ToJsonString());
    }

    /// <summary>画面上这种颜色占的地方；连着不到二十个像素的是图标和字的边，不算。</summary>
    private static (int Left, int Top, int Width, int Height) Box(Shot shot, (byte R, byte G, byte B) color)
    {
        int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
        for (var y = 0; y < Screen.Height; y++)
            for (int x = 0, run = 0; x < Screen.Width; x++)
            {
                run = shot[x, y] is var p && Math.Abs(p.R - color.R) < 6 && Math.Abs(p.G - color.G) < 6 && Math.Abs(p.B - color.B) < 6 ? run + 1 : 0;
                if (run >= 20) (left, top, right, bottom) = (Math.Min(left, x - run + 1), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
            }
        return right < 0 ? default : (left, top, right - left + 1, bottom - top + 1);
    }

    internal static void Paint(string path, int width, int height, (byte R, byte G, byte B) color)
    {
        var pixels = new byte[width * height * 3];
        for (var i = 0; i < pixels.Length; i += 3) (pixels[i], pixels[i + 1], pixels[i + 2]) = color;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Rgb24, null, pixels, width * 3)));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
