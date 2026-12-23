using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace DJCat.Probe;

/// <summary>
/// 本机上的假应用市场：HTTPS，目录、图片和安装包都是现做的，安装包故意给得很慢。证书当场生成，装进这台 CI 机器的信任列表。
/// </summary>
internal sealed class StoreServer : IDisposable
{
    public const string Address = "https://localhost:8443";
    private readonly WebApplication _app;
    private readonly byte[] _package;

    /// <summary>安装包里、装好以后都是这个程序：一扇标题写着“画板 {参数}”的窗口。</summary>
    public const string Program = "board.exe";

    private readonly JsonArray _apps = [];

    public StoreServer(string folder)
    {
        _package = Package(Compile(folder));
        for (var id = 1; id <= 9; id++) _apps.Add(App(id));

        byte[] ad = Picture(1600, 400, Colors.SeaGreen, Colors.SteelBlue), board = Picture(128, 128, Colors.Orange, Colors.Crimson), ruler = Icon(Picture(64, 64, Colors.MediumPurple, Colors.Gold));
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        var certificate = Certificate();
        builder.WebHost.UseKestrelHttpsConfiguration().ConfigureKestrel(o => o.Listen(IPAddress.Loopback, 8443, l => l.UseHttps(certificate)));
        _app = builder.Build();
        _app.Run(async context =>
        {
            var path = context.Request.Path.Value!;
            var result = path switch
            {
                "/app-store/catalog" => Results.Text(new JsonObject { ["apps"] = _apps.DeepClone(), ["ads"] = Ads() }.ToJsonString(), "application/json"),
                _ when path.EndsWith("/download") => Results.Stream(new Slow(_package), "application/zip", enableRangeProcessing: true),
                "/ad.png" => Results.Bytes(ad, "image/png"),
                "/board.png" => Results.Bytes(board, "image/png"),
                "/clock.svg" => Results.Text("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 48 48"><circle cx="24" cy="24" r="20" fill="#0078d4"/><path d="M24 12v12l8 6" stroke="#fff" stroke-width="3" fill="none"/></svg>""", "image/svg+xml"),
                "/ruler.ico" => Results.Bytes(ruler, "image/x-icon"),
                "/broken.png" => Results.Bytes([1, 2, 3], "image/png"),
                _ => Results.NotFound(),
            };
            await result.ExecuteAsync(context);
        });
        _app.StartAsync().Wait();
    }

    private static JsonObject App(int id) => new()
    {
        ["id"] = id,
        ["name"] = id switch { 1 => "画板", 2 => "计时器", 3 => "直尺", _ => $"课堂工具 {id}" },
        ["developer"] = "XUESHENG", ["version"] = "2.0",
        ["description"] = id == 1 ? "在课件上写字画图，写完可以存成图片。说明写得很长很长，长到卡片上两行也放不下，后面的要用省略号代替，点进去才看得到全部。" : $"第 {id} 个应用的说明。",
        ["install_dir"] = $"app{id}", ["download_count"] = 12345 * id, ["recommended"] = id <= 4, ["recommended_order"] = 10 - id, ["manifest_revision"] = 1,
        ["icon_url"] = Address + id switch { 1 => "/board.png", 2 => "/clock.svg", 3 => "/ruler.ico", 4 => "/broken.png", _ => "/missing.png" },
        ["announcement"] = id == 1 ? "第一次打开要选择保存位置。" : "",
        ["open_action"] = Launch(),
        ["packages"] = new JsonObject { ["x86_64"] = new JsonObject { ["enabled"] = id != 9 } },
        ["presets"] = id == 1 ? new JsonArray(new JsonObject { ["id"] = 1, ["title"] = "空白画板", ["description"] = "直接打开一张白纸", ["action"] = Launch("blank") }) : [],
    };

    public static JsonObject Launch(params string[] arguments) => new()
    {
        ["type"] = "program", ["target"] = Program, ["arguments"] = new JsonObject { ["args"] = new JsonArray([.. arguments.Select(a => (JsonNode)a)]) },
    };

    private static JsonArray Ads() =>
    [
        new JsonObject { ["title"] = "计时器更新了", ["description"] = "支持分组计时，投在大屏上看得清清楚楚", ["image_url"] = Address + "/ad.png", ["app_id"] = 2, ["button_type"] = "app" },
        new JsonObject { ["title"] = "第二条广告", ["description"] = "", ["image_url"] = Address + "/ad.png", ["button_type"] = "url", ["button_url"] = "https://example.com" },
    ];

    /// <summary>用系统自带的编译器做一个小程序。</summary>
    public static byte[] Compile(string folder)
    {
        string source = Path.Combine(folder, "board.cs"), exe = Path.Combine(folder, Program);
        File.WriteAllText(source, """
            class Board {
                [System.STAThread] static void Main(string[] args) {
                    var form = new System.Windows.Forms.Form { Text = ("画板 " + string.Join(" ", args)).Trim(), Width = 400, Height = 200, StartPosition = System.Windows.Forms.FormStartPosition.Manual, Location = new System.Drawing.Point(20, 700) };
                    System.Windows.Forms.Application.Run(form);
                }
            }
            """, new UTF8Encoding(true));
        var csc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
        using var compile = Process.Start(new ProcessStartInfo(csc, ["/nologo", "/target:winexe", $"/out:{exe}", source]) { UseShellExecute = false })!;
        compile.WaitForExit();
        return compile.ExitCode == 0 ? File.ReadAllBytes(exe) : throw new ProbeFailed("示例程序没编译成");
    }

    /// <summary>程序加上 6 MB 压不小的内容，好看清下载的过程。</summary>
    private static byte[] Package(byte[] program)
    {
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add("root/" + Program, program);
            Add("root/data.bin", RandomNumberGenerator.GetBytes(6 << 20));
            void Add(string name, byte[] content)
            {
                using var entry = archive.CreateEntry(name).Open();
                entry.Write(content);
            }
        }
        return zip.ToArray();
    }

    private static byte[] Picture(int width, int height, Color from, Color to)
    {
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            context.DrawRectangle(new LinearGradientBrush(from, to, 45), null, new Rect(0, 0, width, height));
            context.DrawEllipse(Brushes.White, null, new Point(width / 2.0, height / 2.0), height / 4.0, height / 4.0);
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        using var file = new MemoryStream();
        new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } }.Save(file);
        return file.ToArray();
    }

    /// <summary>只有一张图的 ICO。</summary>
    private static byte[] Icon(byte[] png)
    {
        using var file = new MemoryStream();
        using var writer = new BinaryWriter(file);
        foreach (var value in (short[])[0, 1, 1]) writer.Write(value);
        foreach (var value in (byte[])[64, 64, 0, 0]) writer.Write(value);
        writer.Write((short)1);
        writer.Write((short)32);
        writer.Write(png.Length);
        writer.Write(22);
        writer.Write(png);
        return file.ToArray();
    }

    private static X509Certificate2 Certificate()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        request.CertificateExtensions.Add(names.Build());
        using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        using var trusted = new X509Store(StoreName.Root, StoreLocation.LocalMachine); // 当前用户的列表会弹框问
        trusted.Open(OpenFlags.ReadWrite);
        trusted.Add(X509CertificateLoader.LoadCertificate(made.Export(X509ContentType.Cert)));
        // 临时密钥 Windows 的 TLS 用不了，绕一圈 PFX。
        return X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null);
    }

    public void Dispose() => _app.DisposeAsync().AsTask().Wait();

    /// <summary>每 64 KB 等一会儿。</summary>
    private sealed class Slow(byte[] content) : MemoryStream(content, writable: false)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
        {
            await Task.Delay(250, cancel);
            return Read(buffer.Span[..Math.Min(buffer.Length, 64 << 10)]);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancel) => ReadAsync(buffer.AsMemory(offset, count), cancel).AsTask();
    }
}
