using System.Collections.Specialized;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using static DJCat.Probe.ShellProbe;

namespace DJCat.Probe;

/// <summary>往投送编辑器里粘贴：截图、复制的文件、网页图文、纯文字、拖入和「插入图片」，每次都能一步撤销。</summary>
internal static partial class PasteProbe
{
    private const string WebPicture = "https://github.githubassets.com/favicons/favicon.png";

    public static void Run(Target target, string shots)
    {
        Directory.CreateDirectory(target.Data);
        var folder = Path.Combine(Path.GetDirectoryName(target.Folder)!, "图 片");
        Directory.CreateDirectory(folder);
        string red = Path.Combine(folder, "红.png"), blue = Path.Combine(folder, "蓝.PNG"), note = Path.Combine(folder, "说明.txt");
        Paint(red, Colors.Red);
        Paint(blue, Colors.Blue);
        File.WriteAllText(note, "不是图片");
        // 上次投送里还用着“旧1”，“旧2”没有用了。
        var pasted = Path.Combine(target.Data, "粘贴图片");
        Directory.CreateDirectory(pasted);
        foreach (var name in (string[])["旧1.png", "旧2.png"]) File.Copy(red, Path.Combine(pasted, name), true);
        File.WriteAllText(target.SettingsFile, new JsonObject
        {
            ["Personalization"] = new JsonObject { ["ThemeMode"] = "Light", ["ThemeColorPreset"] = "系统蓝" },
            ["HomePage"] = new JsonObject { ["SchemaVersion"] = 3 },
            ["Software"] = new JsonObject { ["Geometry"] = "300,60,1100,900" },
            ["Broadcast"] = new JsonObject { ["MarkdownEnabled"] = true, ["ConfirmBeforeClose"] = false, ["LastBroadcast"] = new JsonObject { ["title"] = "旧", ["content"] = "![](粘贴图片/旧1.png)", ["isMarkdown"] = true, ["active"] = false } },
        }.ToJsonString());

        var ui = new Ui(target, shots, "paste");
        ui.Start();
        Target.Wait("没用的旧图删掉了", () => !File.Exists(Path.Combine(pasted, "旧2.png")));
        Check("上次投送用着的留着", File.Exists(Path.Combine(pasted, "旧1.png")));
        ui.Tap("全屏投送", ControlType.Button);
        ui.Tap("ContentInput", ControlType.Edit);

        // 截图：Ctrl+V，自成一行，一步撤销。
        ui.Type("ContentInput", "第一行");
        Input.Key(VIRTUAL_KEY.VK_END);
        Clip(data => data.SetImage(Solid(300, 200, Colors.Lime)));
        Input.Key(VIRTUAL_KEY.VK_V, VIRTUAL_KEY.VK_CONTROL);
        Target.Wait("截图贴进来", () => ShortNames().Match(Text(ui)).Success);
        var screenshot = ShortNames().Match(Text(ui)).Value;
        Check("截图另起一行", Text(ui) == $"第一行\n![]({screenshot})", Text(ui));
        Target.Wait("截图存下来了", () => File.Exists(Path.Combine(target.Data, screenshot)));
        Check("存的就是那张截图", Color(Path.Combine(target.Data, screenshot)) is (300, 200, { R: 0, G: 255, B: 0 }), $"{Color(Path.Combine(target.Data, screenshot))}");
        Undo("截图", "第一行");

        // 资源管理器里复制的文件：每张图一行，不是图片的不要。
        Clip(data => data.SetFileDropList([red, note, blue]));
        ui.Tap("粘贴", ControlType.Button);
        Target.Wait("两张图贴进来", () => ShortNames().Count(Text(ui)) == 2);
        Check("每张图一行", Regex.IsMatch(Text(ui), @"^第一行\n!\[\]\(粘贴图片/[\d-]+\.png\)\n!\[\]\(粘贴图片/[\d-]+\.png\)$"), Text(ui));
        ui.Save("files");
        Undo("两张图", "第一行");
        Clip(data => data.SetFileDropList([note]));
        ui.Tap("粘贴", ControlType.Button);
        ui.Find("剪贴板里没有文字或图片");
        ui.Save("nothing");
        Check("不是图片的文件不贴", Text(ui) == "第一行", Text(ui));

        // 网页图文：先写网址，下载好了换成短名字；换过以后撤销还是一步。
        Clip(data =>
        {
            data.SetText("标题 第一条 第二条");
            data.SetData(DataFormats.Html, Html($"<h2>标题</h2><ul><li>第<b>一</b>条</li><li>第二条</li></ul><img src=\"{WebPicture}\"><table><tr><td>语文</td></tr></table>"));
        });
        Input.Key(VIRTUAL_KEY.VK_INSERT, VIRTUAL_KEY.VK_SHIFT);
        Target.Wait("图文贴进来", () => Text(ui).Contains("**标题**\n\n- 第**一**条\n- 第二条\n\n![]("));
        Target.Wait("网页图片下载好了", () => ShortNames().Match(Text(ui)) is { Success: true } found && File.Exists(Path.Combine(target.Data, found.Value)), 30);
        ui.Save("web");
        Check("表格也在", Text(ui).EndsWith("\n\n| 语文 |\n| --- |"), Text(ui));
        Undo("图文", "第一行");

        // 纯文字原样贴在光标处。
        Input.Key(VIRTUAL_KEY.VK_HOME);
        Clip(data => data.SetText("**原样**\r\n- "));
        Input.Key(VIRTUAL_KEY.VK_V, VIRTUAL_KEY.VK_CONTROL);
        Target.Wait("文字贴进来", () => Text(ui) == "**原样**\n- 第一行");
        Undo("文字", "第一行");

        // 拖一张图到第二行右边松手，插在第二行后面。
        ui.Type("ContentInput", "第一行\n第二行\n第三行");
        Thread.Sleep(300);
        var line = ((TextPattern)ui.Find("ContentInput", ControlType.Edit).GetCurrentPattern(TextPattern.Pattern)).DocumentRange.FindText("第二行", false, false).GetBoundingRectangles()[0];
        DragFrom(blue, (int)line.Right + 300, (int)(line.Top + line.Height / 2), () => ui.Save("dragging"));
        Target.Wait("拖进来的图", () => ShortNames().IsMatch(Text(ui)));
        Check("插在松手的那一行后面", Regex.IsMatch(Text(ui), @"^第一行\n第二行\n!\[\]\(粘贴图片/[\d-]+\.png\)\n第三行$"), Text(ui));
        ui.Bring();
        ui.Tap("ContentInput", ControlType.Edit);
        Undo("拖入", "第一行\n第二行\n第三行");

        // 插入图片：系统的选择窗口。
        ui.Type("ContentInput", "");
        ui.Tap("插入图片", ControlType.Button);
        HomeProbe.ChooseFile(target, ui, red);
        Target.Wait("选的图插进来", () => ShortNames().IsMatch(Text(ui)));
        ui.Tap("ProjectButton");
        var window = Target.Wait("投送窗口", () => target.Windows().FirstOrDefault(w => w.Title == "投送").Handle);
        Target.Wait("投送里看得到它", () => Screen.Capture() is var shot && shot[Screen.Width / 20, 200] is { R: > 240, G: < 20, B: < 20 });
        ui.Save("projected");
        var (x, y) = Ui.Center(Target.Find(window, "编辑", ControlType.Button));
        Input.Click(x, y);
        Target.Wait("回到主窗口", target.MainWindow);

        // 没勾 Markdown：图片不插，说明为什么。
        ui.Type("ContentInput", "");
        ui.Tap("MarkdownBox", ControlType.CheckBox);
        Check("插入图片按不动", !ui.Find("插入图片", ControlType.Button).Current.IsEnabled);
        Clip(data => data.SetFileDropList([red]));
        ui.Tap("粘贴", ControlType.Button);
        ui.Find("图片要先勾上右上角的「使用 Markdown 语法」才能投送");
        ui.Save("needs-markdown");
        Check("什么都没插", Text(ui) == "", Text(ui));
        var log = target.Log();
        Check("日志里没有错误", !log.Contains("| ERROR") && !log.Contains("读不了要粘贴的内容"), log);

        void Undo(string what, string expected)
        {
            Input.Key(VIRTUAL_KEY.VK_Z, VIRTUAL_KEY.VK_CONTROL);
            Thread.Sleep(300);
            Check($"{what}一步撤销", Text(ui) == expected, Text(ui));
            ui.Type("ContentInput", expected); // 撤销没做对也接着往下试
            Input.Key(VIRTUAL_KEY.VK_END);
        }
    }

    private static string Text(Ui ui) => ((ValuePattern)ui.Find("ContentInput", ControlType.Edit).GetCurrentPattern(ValuePattern.Pattern)).Current.Value.ReplaceLineEndings("\n");

    /// <summary>剪贴板和拖动只能在 STA 线程上用。</summary>
    private static void Sta(Action act)
    {
        Exception? failed = null;
        var thread = new Thread(() => { try { act(); } catch (Exception e) { failed = e; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failed is not null) throw new ProbeFailed($"剪贴板或拖动没做成：{failed.Message}");
    }

    private static void Clip(Action<DataObject> fill) => Sta(() =>
    {
        var data = new DataObject();
        fill(data);
        Clipboard.SetDataObject(data, copy: true);
    });

    /// <summary>从左上角的一个小窗口里把文件拖到屏幕上的这一点。小窗口在另一个普通权限的进程里，和从资源管理器里拖一样。</summary>
    private static void DragFrom(string file, int x, int y, Action halfway)
    {
        using var source = Ordinary.Start(Environment.ProcessPath!, ["drag-source", file]);
        Target.Wait("拖动的小窗口", () => Desk.Find(DragTitle) != 0);
        Thread.Sleep(800);
        Target.Wait("小窗口接到按下", () =>
        {
            Input.Move(100, 100);
            Input.Nudge();
            Thread.Sleep(100);
            Input.Down();
            Thread.Sleep(300);
            if (Desk.Find(Dragging) != 0) return true;
            Input.Up();
            return false;
        });
        for (var i = 1; i <= 20; i++)
        {
            Thread.Sleep(20);
            Input.Move(100 + (x - 100) * i / 20, 100 + (y - 100) * i / 20);
        }
        Thread.Sleep(300);
        Input.Nudge();
        halfway();
        Input.Up();
        for (var i = 0; i < 10 && !source.WaitForExit(500); i++) Input.Nudge(); // 拖动只在来了鼠标消息时才看松没松手
        if (!source.HasExited) source.Kill();
        Console.WriteLine($"拖动的结果：{(source.HasExited ? (DragDropEffects)source.ExitCode : "没有结束")}");
    }

    private const string DragTitle = "探测：拖动", Dragging = "探测：正在拖动";

    /// <summary>开一个小窗口，按住它就开始拖这些文件；松手后退出，退出码是对方收下的方式。</summary>
    public static int OfferDrag(string[] files)
    {
        var effects = DragDropEffects.None;
        var thread = new Thread(() =>
        {
            var window = new Window { Title = DragTitle, Left = 0, Top = 0, Width = 200, Height = 200, Topmost = true, ShowInTaskbar = false, WindowStyle = WindowStyle.None, Content = new Border { Background = Brushes.Gold } };
            window.MouseLeftButtonDown += (_, _) =>
            {
                window.Title = Dragging;
                effects = DragDrop.DoDragDrop(window, new DataObject(DataFormats.FileDrop, files), DragDropEffects.Copy);
                window.Close();
            };
            window.ShowDialog();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return (int)effects;
    }

    /// <summary>剪贴板里的 HTML 要带一段头，写明各部分从第几个字节开始。</summary>
    private static string Html(string fragment)
    {
        const string header = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n", open = "<html><body><!--StartFragment-->", close = "<!--EndFragment--></body></html>";
        int start = string.Format(header, 0, 0, 0, 0).Length, from = start + open.Length, to = from + Encoding.UTF8.GetByteCount(fragment);
        return string.Format(header, start, to + close.Length, from, to) + open + fragment + close;
    }

    private static BitmapSource Solid(int width, int height, Color color)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (color.B, color.G, color.R, 255);
        return BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4);
    }

    private static void Paint(string path, Color color)
    {
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(Solid(400, 300, color)) } };
        using var file = File.Create(path);
        encoder.Save(file);
    }

    private static (int Width, int Height, Color Color) Color(string path)
    {
        using var file = File.OpenRead(path);
        var frame = new FormatConvertedBitmap(BitmapDecoder.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0], PixelFormats.Bgra32, null, 0);
        var pixel = new byte[4];
        frame.CopyPixels(new Int32Rect(frame.PixelWidth / 2, frame.PixelHeight / 2, 1, 1), pixel, 4, 0);
        return (frame.PixelWidth, frame.PixelHeight, System.Windows.Media.Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]));
    }

    [GeneratedRegex(@"粘贴图片/[0-9]{8}-[0-9]+\.[a-z]+")]
    private static partial Regex ShortNames();
}
