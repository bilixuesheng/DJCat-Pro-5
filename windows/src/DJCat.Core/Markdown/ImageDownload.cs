using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;

namespace DJCat.Core.Markdown;

/// <summary>下载正文里的网络图片。每次连接都先查出地址、确认是公网的，再连查到的那个地址，不让网址指到内网去。</summary>
public static class ImageDownload
{
    private const int MaxBytes = 10 * 1024 * 1024;

    private static readonly SemaphoreSlim Slots = new(8);

    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        UseProxy = false, // 走代理的话，连到哪里就不由这里说了算
        UseCookies = false,
        MaxAutomaticRedirections = 5,
        ConnectTimeout = TimeSpan.FromSeconds(10),
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(10),
        ConnectCallback = Connect,
    }) { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = MaxBytes };

    /// <summary>取回图片的内容；连不上、不是公网地址、超过 10 MB 或 30 秒都抛异常。</summary>
    public static async Task<byte[]> Fetch(string url, CancellationToken cancel)
    {
        await Slots.WaitAsync(cancel);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url) { Headers = { Accept = { new MediaTypeWithQualityHeaderValue("image/*") }, AcceptEncoding = { new("identity") } } };
            using var response = await Http.SendAsync(request, cancel); // 边收边量，超了就停
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsByteArrayAsync(cancel);
        }
        finally { Slots.Release(); }
    }

    private static async ValueTask<Stream> Connect(SocketsHttpConnectionContext context, CancellationToken cancel)
    {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancel);
        if (addresses.Length == 0 || !addresses.All(ImageAddress.IsPublic)) throw new HttpRequestException("远程图片地址不安全");
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, cancel);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
