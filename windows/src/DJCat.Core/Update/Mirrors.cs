using System.Runtime.CompilerServices;
using System.Text;
using DJCat.Core.AppStore;
using DJCat.Core.Diagnostics;
using DJCat.Core.Network;

namespace DJCat.Core.Update;

/// <summary>
/// 发布的包在 GitHub 上，也能经镜像拿到。所有来源同时问，签名对不上的当作没有答复，所以镜像不需要可信。
/// 理由见 docs/adr/0020-incremental-client-update.md。
/// </summary>
/// <param name="releases">Releases 页面的地址。</param>
/// <param name="prefixes">直接拼在完整地址前面；空的是直连。</param>
/// <param name="key">发布密钥的公钥（PEM）；没有就谁也不问。</param>
public sealed class Mirrors(HttpClient http, string releases, IReadOnlyList<string> prefixes, string? key)
{
    private const int LongestText = 64 * 1024;

    /// <summary>取自 Ghost Downloader 的列表，与 Pro 5 相同。</summary>
    private static readonly string[] Everyone =
    [
        "",
        "https://gh-proxy.com/",
        "https://gh-proxy.org/",
        "https://cdn.gh-proxy.org/",
        "https://edgeone.gh-proxy.org/",
        "https://hk.gh-proxy.org/",
        "https://gh.monlor.com/",
        "https://gitproxy.mrhjx.cn/",
        "https://fastgit.cc/",
        "https://github.ednovas.xyz/",
        "https://ghproxy.monkeyray.net/",
        "https://gh.nxnow.top/",
        "https://ghfile.geekertao.top/",
        "https://ghproxy.net/",
    ];

    /// <summary>都不答复时等这么久。</summary>
    internal TimeSpan Longest { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>镜像可能还留着上一版的清单：有一个答复了，再给别的来源这么久。</summary>
    internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>平时用的。探测用环境变量 DJCAT_RELEASES 和 DJCAT_RELEASE_KEY（公钥文件）换成自己的服务器。</summary>
    public static Mirrors Usual(HttpClient http) =>
        Environment.GetEnvironmentVariable("DJCAT_RELEASES") is { Length: > 0 } other
            ? new(http, other, [""], Environment.GetEnvironmentVariable("DJCAT_RELEASE_KEY") is { Length: > 0 } pem ? File.ReadAllText(pem) : null)
            : new(http, "https://github.com/bilixuesheng/DJCat-Pro-5/releases", Everyone, ReleaseList.Key());

    /// <summary>最新的正式版；一个有效的答复都没有是 null。</summary>
    public async Task<ReleaseList?> Latest(CancellationToken cancel)
    {
        ReleaseList? newest = null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(Longest);
        await foreach (var answer in Task.WhenEach(Ask("latest/download", limit.Token)).ConfigureAwait(false))
        {
            // 预览版的清单用同一把密钥签名，不能让镜像拿它冒充最新的正式版。
            if ((await answer.ConfigureAwait(false)).List is not { } list || AppVersion.IsPreview(list.Version)) continue;
            if (newest is null) limit.CancelAfter(Patience);
            if (newest is null || AppVersion.IsNewer(list.Version, newest.Version)) newest = list;
        }
        cancel.ThrowIfCancellationRequested();
        return newest;
    }

    /// <summary>有这一版的来源，谁先答复谁在前。</summary>
    /// <returns><c>Root</c> 接上文件名就能下载。</returns>
    internal async IAsyncEnumerable<(string Root, ReleaseList List)> Offering(string version, [EnumeratorCancellation] CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(Longest);
        try
        {
            await foreach (var answer in Task.WhenEach(Ask($"download/v{version}", limit.Token)).ConfigureAwait(false))
                if (await answer.ConfigureAwait(false) is { List: { } list } found && list.Version == version) yield return (found.Root, list);
        }
        finally { await limit.CancelAsync().ConfigureAwait(false); }
    }

    private Task<(string Root, ReleaseList? List)>[] Ask(string folder, CancellationToken cancel) => key is null ? [] : [.. prefixes.Select(async prefix =>
    {
        var root = $"{prefix}{releases}/{folder}/";
        try
        {
            var (text, signature) = (Text(root + ReleaseList.Name, cancel), Text(root + ReleaseList.Signature, cancel));
            await Task.WhenAll(text, signature).ConfigureAwait(false);
            return (root, (ReleaseList?)ReleaseList.Read(await text.ConfigureAwait(false), Encoding.ASCII.GetString(await signature.ConfigureAwait(false)), key));
        }
        catch (InvalidDataException e) { Log.Warn($"没有采用 {Name(prefix)} 给的发布清单：{e.Message}"); }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException) { }
        return (root, null);
    })];

    private async Task<byte[]> Text(string address, CancellationToken cancel)
    {
        using var response = await http.Get(address, null, cancel).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw Web.Refused(response.StatusCode);
        await using var body = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
        var (buffer, length) = (new byte[LongestText], 0);
        while (await Web.Read(body, buffer.AsMemory(length), cancel).ConfigureAwait(false) is > 0 and var count)
            if ((length += count) == buffer.Length) throw new IOException("答复太长"); // 镜像的出错页
        return buffer[..length];
    }

    private static string Name(string prefix) => prefix.Length == 0 ? "GitHub" : new Uri(prefix).Host;
}
