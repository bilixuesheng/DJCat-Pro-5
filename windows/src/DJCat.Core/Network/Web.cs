using System.Net;
using System.Net.Http.Headers;

namespace DJCat.Core.Network;

/// <summary>
/// 联网的共同规则：从头到尾只走 HTTPS，有一跳不是就抛 <see cref="IOException"/>；30 秒收不到一个字节算断线。
/// 连不上和被拒绝是 <see cref="HttpRequestException"/>，被拒绝时带着状态码。说明都可以直接给人看。
/// </summary>
public static class Web
{
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(30);

    public static HttpClient Create() => new(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(10) })
    {
        Timeout = Timeout.InfiniteTimeSpan,
        DefaultRequestHeaders = { UserAgent = { new ProductInfoHeaderValue("DJCat", "6") } },
    };

    /// <summary>不能带用户名密码的 HTTPS 网址；不是的返回 null。</summary>
    public static string? Https(string? address)
    {
        address = address?.Trim() ?? "";
        return address.IndexOfAny(['\r', '\n', '\0']) < 0 && Uri.TryCreate(address, UriKind.Absolute, out var uri)
            && uri is { Scheme: "https", Host.Length: > 0, UserInfo.Length: 0 } ? "https" + address[5..] : null;
    }

    /// <summary>只等到回应的开头；内容用 <see cref="Read"/> 读。状态码由调用的人看，不合意就 <see cref="Refused"/>。</summary>
    public static async Task<HttpResponseMessage> Get(this HttpClient http, string address, RangeHeaderValue? range, CancellationToken cancel)
    {
        if (Https(address) is null) throw NotSecure();
        using var request = new HttpRequestMessage(HttpMethod.Get, address) { Headers = { Range = range } };
        var response = await Watch(c => http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, c), cancel).ConfigureAwait(false);
        // HttpClient 自己跟着跳转，只有从 HTTPS 跳去 HTTP 时停下，把那个 3xx 交回来。
        if ((int)response.StatusCode is not (>= 300 and < 400)) return response;
        response.Dispose();
        throw NotSecure();
    }

    public static Task<int> Read(Stream body, Memory<byte> buffer, CancellationToken cancel) => Watch(c => body.ReadAsync(buffer, c).AsTask(), cancel);

    public static HttpRequestException Refused(HttpStatusCode status) => new($"服务器返回 HTTP {(int)status}", null, status);

    private static IOException NotSecure() => new("链接必须保持 HTTPS");

    private static async Task<T> Watch<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(Silence);
        try
        {
            return await work(limit.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or HttpRequestException or OperationCanceledException && !cancel.IsCancellationRequested)
        {
            throw new HttpRequestException("无法连接服务器，请检查网络", e);
        }
    }
}
