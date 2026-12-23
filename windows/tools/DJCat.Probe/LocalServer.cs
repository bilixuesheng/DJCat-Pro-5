using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

namespace DJCat.Probe;

/// <summary>本机上的假服务器，<c>https://localhost:端口</c>：程序只肯走 HTTPS，证书当场生成，装进这台 CI 机器的信任列表。</summary>
internal static class LocalServer
{
    public static WebApplication Build(int port)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        var certificate = Certificate();
        builder.WebHost.UseKestrelHttpsConfiguration().ConfigureKestrel(o => o.Listen(IPAddress.Loopback, port, l => l.UseHttps(certificate)));
        return builder.Build();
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
}
