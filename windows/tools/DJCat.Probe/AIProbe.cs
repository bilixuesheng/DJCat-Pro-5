using System.IO;
using System.Net;
using System.Text.Json.Nodes;
using System.Windows.Automation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using static DJCat.Probe.ShellProbe;

namespace DJCat.Probe;

/// <summary>AI 整理：对话框、整理并投送、取消、失败、额度不足和设置，对着本机上的假服务器。</summary>
internal static class AIProbe
{
    private const string Picture = "粘贴图片/小图.png";
    private static readonly string Source = $"语文 练习册第12页\n![小图]({Picture})\n数学 订正试卷";
    private static readonly string Result = string.Concat(Enumerable.Range(1, 12).Select(i => $"- **科目 {i}**：练习册第 {i} 页，写完订正\n")) + "【图1】\n最后一行";

    public static void Run(Target target, string shots)
    {
        using var server = new Server();
        target.Server = Server.Address;
        Directory.CreateDirectory(Path.Combine(target.Data, "粘贴图片"));
        Configure("Light");
        var ui = new Ui(target, shots, "ai");
        ui.Start();
        ProjectionProbe.Paint(Path.Combine(target.Data, "粘贴图片", "小图.png"), 3000, 1500, (200, 30, 180)); // 启动时会清掉没有投送用着的
        Target.Wait("报到拿到机器码", () => (string?)ui.Saved("AIMarkdown", "MachineCode") == "DJ-123456");

        ui.Tap("全屏投送", ControlType.Button);
        ui.Type("TitleInput", "今日作业");
        ui.Type("ContentInput", Source);
        ui.Tap("AI 整理 Markdown", ControlType.Button);
        ui.Find("开始整理");
        Target.Wait("问到额度", () => Quota().Contains("剩余 12/15"));
        ui.Save("dialog");
        Check("额度那一行", Quota() == "剩余 12/15　·　当前每次扣 1 点　·　双倍时段：北京时间 9:00–12:00、14:00–18:00　·　每天 0 点刷新　·　禁止滥用　·　设置中可自定义风格", Quota());
        ui.Tap("开始整理", ControlType.Button);
        Thread.Sleep(900);
        ui.Save("dialog-running");
        Check("边收边显示", ProjectionProbe.Text(ui, "Input") is { Length: > 10 } part && part.Length < Result.Length, ProjectionProbe.Text(ui, "Input"));
        ui.Find("使用结果");
        ui.Save("dialog-done");
        var body = server.Asked[^1];
        Check("正文里的图换成标记，图片一起发", (string?)body["content"] == Source.Replace($"![小图]({Picture})", "【图1】") && body["images"] is JsonArray { Count: 1 } images && (string?)images[0]!["marker"] == "【图1】" && Jpeg(images[0]!), body.ToJsonString()[..200]);
        ui.Tap("使用结果", ControlType.Button);
        Thread.Sleep(500);
        var organized = Result.Replace("【图1】", $"![小图]({Picture})");
        Check("结果换进正文，图片换回原样", ProjectionProbe.Text(ui, "ContentInput") == organized, ProjectionProbe.Text(ui, "ContentInput"));

        // 整理并投送：途中取消就照原文投送。
        ui.Tap("OrganizeBox");
        Target.Wait("按钮跟着变", () => ui.Exists("整理并投送"));
        ui.Type("ContentInput", Source);
        ui.Save("editor");
        ui.Tap("ProjectButton");
        ui.Save("editor-running");
        Check("整理时别的都按不动", !ui.Find("TitleInput").Current.IsEnabled && !ui.Find("粘贴", ControlType.Button).Current.IsEnabled && ui.Find("ProjectButton").Current.Name == "取消");
        ui.Tap("ProjectButton");
        Projected("取消就照原文投送", Source, close: "编辑");
        Check("回来还是原文", ProjectionProbe.Text(ui, "ContentInput") == Source, ProjectionProbe.Text(ui, "ContentInput"));
        ui.Tap("ProjectButton");
        Projected("整理完自动投送", organized, close: "关闭");

        // 失败：说原因，正文还在；服务端说点数用完了，下次就按原文投送。
        ui.Tap("全屏投送", ControlType.Button);
        ui.Type("ContentInput", "出错");
        ui.Tap("ProjectButton");
        ui.Find("今天的次数用完了。");
        ui.Save("failed");
        ui.Tap("确定", ControlType.Button);
        Check("失败后正文还在，按钮说额度不足", ProjectionProbe.Text(ui, "ContentInput") == "出错" && ui.Find("ProjectButton").Current.Name == "投送（额度不足）");
        ui.Type("ContentInput", string.Concat(Enumerable.Range(1, 6).Select(i => $"![]({i}.png)\n")));
        ui.Tap("AI 整理 Markdown", ControlType.Button);
        Target.Wait("问到额度", () => Quota().Contains("剩余 12/15"));
        ui.Tap("开始整理", ControlType.Button);
        ui.Find("图片太多");
        ui.Save("dialog-many");
        ui.Tap("取消", ControlType.Button);

        ui.Tap("返回");
        ui.Tap("确定", ControlType.Button);
        ui.Tap("设置");
        ui.Tap("全屏投送", ControlType.Button);
        ui.Tap("AI 整理", ControlType.Button);
        ui.Find("12 / 15");
        ((TogglePattern)ui.Find("自定义微调 Markdown 风格", ControlType.Button).GetCurrentPattern(TogglePattern.Pattern)).Toggle();
        ui.Type("自定义微调 Markdown 风格的内容", new string('字', 4100));
        ui.Find("4000 / 4000 · 已截去超出内容");
        ui.Save("settings");
        Target.Wait("风格存进设置", () => ((string?)ui.Saved("AIMarkdown", "CustomStyle"))?.Length == 4000);
        ui.Type("自定义微调 Markdown 风格的内容", "标题加粗");
        ui.Find("4 / 4000");

        // 深色主题下的光带，用上刚写的风格。
        Target.Wait("风格存进设置", () => (string?)ui.Saved("AIMarkdown", "CustomStyle") == "标题加粗");
        target.Process.Kill();
        target.Process.WaitForExit();
        Configure("Dark");
        ui.Start();
        ui.Tap("全屏投送", ControlType.Button);
        ui.Type("ContentInput", Source);
        ui.Tap("ProjectButton");
        ui.Save("dark-1");
        ui.Save("dark-2");
        Check("风格一起发", (string?)server.Asked[^1]["custom_style"] == "标题加粗");
        var log = target.Log();
        Check("日志里没有错误", !log.Contains("| ERROR"), log);

        string Quota() => ui.Find("QuotaText").Current.Name;

        void Projected(string what, string content, string close)
        {
            var window = Target.Wait("投送窗口", () => target.Windows().FirstOrDefault(w => w.Title == "投送").Handle, 20);
            Thread.Sleep(500);
            Check(what, (string?)ui.Saved("Broadcast", "LastBroadcast")?["content"] == content, $"{ui.Saved("Broadcast", "LastBroadcast")}");
            var (x, y) = Ui.Center(Target.Find(window, close, ControlType.Button));
            Input.Click(x, y);
            Target.Wait("回到主窗口", target.MainWindow);
            Thread.Sleep(600);
        }

        void Configure(string theme)
        {
            var root = File.Exists(target.SettingsFile) ? JsonNode.Parse(File.ReadAllText(target.SettingsFile))!.AsObject() : new JsonObject { ["HomePage"] = new JsonObject { ["SchemaVersion"] = 3 }, ["Software"] = new JsonObject { ["Geometry"] = "300,60,1100,900" }, ["Broadcast"] = new JsonObject { ["MarkdownEnabled"] = true, ["ConfirmBeforeClose"] = false } };
            root["Personalization"] = new JsonObject { ["ThemeMode"] = theme, ["ThemeColorPreset"] = "系统蓝" };
            File.WriteAllText(target.SettingsFile, root.ToJsonString());
        }
    }

    /// <summary>长边缩到 2400、不超过 1.5 MB 的 JPEG。</summary>
    private static bool Jpeg(JsonNode image)
    {
        var data = Convert.FromBase64String((string)image["data"]!);
        if (data.Length is 0 or > 1_500_000 || data[0] != 0xFF || data[1] != 0xD8) return false;
        using var file = new MemoryStream(data);
        return System.Windows.Media.Imaging.BitmapFrame.Create(file) is { PixelWidth: 2400, PixelHeight: 1200 };
    }

    /// <summary>只会这一套：正文写着“出错”就说点数用完，别的一段一段慢慢吐出同一个结果。</summary>
    private sealed class Server : IDisposable
    {
        public const string Address = "http://127.0.0.1:8444";
        private readonly WebApplication _app;

        public List<JsonObject> Asked { get; } = [];

        public Server()
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(o => o.Listen(IPAddress.Loopback, 8444));
            _app = builder.Build();
            _app.MapPost("/ai/markdown/register", () => Json("""{"machine_code": "DJ-123456"}"""));
            _app.MapGet("/ai/markdown/quota", () => Json("""{"machine_code": "DJ-123456", "remaining": 12, "limit": 15, "cost": 1, "peak_enabled": true}"""));
            _app.MapPost("/ai/markdown", async context =>
            {
                var body = (await JsonNode.ParseAsync(context.Request.Body))!.AsObject();
                Asked.Add(body);
                var fails = (string?)body["content"] == "出错";
                context.Response.Headers["X-RateLimit-Remaining"] = fails ? "0" : "11";
                context.Response.Headers["X-RateLimit-Cost"] = "1";
                if (fails)
                {
                    context.Response.StatusCode = 429;
                    await context.Response.WriteAsync("""{"message": "今天的次数用完了。"}""");
                    return;
                }
                context.Response.ContentType = "text/event-stream";
                foreach (var piece in Result.Chunk(8))
                {
                    await Send(new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["delta"] = new JsonObject { ["content"] = new string(piece) } }) }.ToJsonString());
                    await Task.Delay(80, context.RequestAborted);
                }
                await Send("""{"choices": [{"delta": {}, "finish_reason": "stop"}]}""");
                await Send("[DONE]");

                async Task Send(string data)
                {
                    await context.Response.WriteAsync($"data: {data}\n\n", context.RequestAborted);
                    await context.Response.Body.FlushAsync(context.RequestAborted);
                }
            });
            _app.StartAsync().Wait();
        }

        private static IResult Json(string text) => Results.Text(text, "application/json");

        public void Dispose() => _app.DisposeAsync().AsTask().Wait();
    }
}
