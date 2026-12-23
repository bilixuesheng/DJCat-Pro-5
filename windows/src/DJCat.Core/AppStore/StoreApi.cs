using System.Text.Json;
using System.Text.Json.Nodes;
using DJCat.Core.Network;

namespace DJCat.Core.AppStore;

/// <summary>应用市场的服务端接口；只读，下载次数由服务端记。</summary>
/// <param name="address">服务端的根地址，平时是 <see cref="ServerApi.Root"/>。</param>
public sealed class StoreApi(HttpClient http, string address)
{
    private readonly Uri _root = new(address.TrimEnd('/') + "/");

    public HttpClient Http { get; } = http;

    public async Task<JsonObject> Catalog(CancellationToken cancel)
    {
        var catalog = new Uri(_root, "app-store/catalog");
        // 探测时在本机起的假目录服务没有证书。安装包和图片没有这个例外。
        using var response = catalog is { Scheme: "http", IsLoopback: true }
            ? await Http.GetAsync(catalog, cancel).ConfigureAwait(false)
            : await Http.Get(catalog.AbsoluteUri, null, cancel).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw Web.Refused(response.StatusCode);
        try
        {
            if (JsonNode.Parse(await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false)) is JsonObject o && o["apps"] is JsonArray) return o;
        }
        catch (JsonException) { }
        throw new StoreException("应用目录格式无效");
    }

    /// <summary>安装包的下载地址；每次下载带一个新的记号，服务端靠它不重复记次数。</summary>
    public string Package(int app, string architecture) => new Uri(_root, $"app-store/apps/{app}/download?arch={architecture}&token={Guid.NewGuid():N}").AbsoluteUri;
}
