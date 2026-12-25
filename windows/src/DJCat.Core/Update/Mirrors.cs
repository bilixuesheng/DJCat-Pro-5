using System.Runtime.CompilerServices;
using System.Text;
using DJCat.Core.AppStore;
using DJCat.Core.Diagnostics;
using DJCat.Core.Network;

namespace DJCat.Core.Update;

/// <summary>
/// 发布的包在 GitHub 上，也能经镜像拿到。所有来源同时问：GitHub 自己给的清单直接算数，镜像的要两家给得一样。
/// 理由见 docs/adr/0020-incremental-client-update.md。
/// </summary>
/// <param name="releases">Releases 页面的地址。</param>
/// <param name="prefixes">直接拼在完整地址前面；空的是 GitHub 自己。</param>
public sealed class Mirrors(HttpClient http, string releases, IReadOnlyList<string> prefixes)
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

    /// <summary>镜像可能还留着上一版的清单：两家给得一样以后，再给 GitHub 和别的镜像这么久。</summary>
    internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>平时用的。探测用环境变量 DJCAT_RELEASES 换成自己的服务器。</summary>
    public static Mirrors Usual(HttpClient http) =>
        Environment.GetEnvironmentVariable("DJCAT_RELEASES") is { Length: > 0 } other
            ? new(http, other, [""])
            : new(http, "https://github.com/bilixuesheng/DJCat-Pro-5/releases", Everyone);

    /// <summary>最新的正式版；没有算数的答复是 null。</summary>
    public async Task<ReleaseList?> Latest(CancellationToken cancel)
    {
        var answers = new List<Answer>();
        ReleaseList? newest = null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(Longest);
        await foreach (var asked in Task.WhenEach(Ask("latest/download", limit.Token)).ConfigureAwait(false))
        {
            if (await asked.ConfigureAwait(false) is not { } answer) continue;
            answers.Add(answer);
            var list = answer.List;
            if (answer.Owner.Length == 0)
            {
                newest = list;
                await limit.CancelAsync().ConfigureAwait(false);
                break;
            }
            if (!Counts(list, answers)) continue;
            if (newest is null) limit.CancelAfter(Patience);
            if (newest is null || AppVersion.IsNewer(list.Version, newest.Version)) newest = list;
        }
        cancel.ThrowIfCancellationRequested();
        return newest;
    }

    /// <summary>有这一版的来源，清单都是算数的那一份；谁先答复谁在前。</summary>
    /// <returns><c>Root</c> 接上文件名就能下载。</returns>
    internal async IAsyncEnumerable<(string Root, ReleaseList List)> Offering(string version, [EnumeratorCancellation] CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(Longest);
        var answers = new List<Answer>();
        ReleaseList? certain = null;
        try
        {
            await foreach (var asked in Task.WhenEach(Ask($"download/v{version}", limit.Token)).ConfigureAwait(false))
            {
                if (await asked.ConfigureAwait(false) is not { } answer || answer.List.Version != version) continue;
                answers.Add(answer);
                if (certain is not null)
                {
                    if (answer.List.Text == certain.Text) yield return (answer.Root, certain);
                    continue;
                }
                if (!Counts(answer.List, answers)) continue;
                certain = answer.List;
                foreach (var same in answers.Where(a => a.List.Text == certain.Text).ToArray()) yield return (same.Root, certain);
            }
        }
        finally { await limit.CancelAsync().ConfigureAwait(false); }
    }

    /// <param name="Owner">镜像是哪一家的；空的是 GitHub 自己。</param>
    private sealed record Answer(string Owner, string Root, ReleaseList List);

    /// <summary>清单算不算数。镜像能随便改它转交的东西，一家说的不够。</summary>
    private static bool Counts(ReleaseList list, IEnumerable<Answer> answers) =>
        answers.Where(a => a.List.Text == list.Text).Select(a => a.Owner).Distinct().ToArray() is { Length: > 1 } or [""];

    /// <summary>gh-proxy.com 和 cdn.gh-proxy.org 是同一家。</summary>
    private static string Owner(string prefix) => prefix.Length == 0 ? "" : new Uri(prefix).Host.Split('.')[^2];

    private Task<Answer?>[] Ask(string folder, CancellationToken cancel) => [.. prefixes.Select(async prefix =>
    {
        var root = $"{prefix}{releases}/{folder}/";
        try
        {
            return new Answer(Owner(prefix), root, ReleaseList.Read(await Text(root + ReleaseList.Name, cancel).ConfigureAwait(false)));
        }
        catch (InvalidDataException e) { Log.Warn($"没有采用 {root} 给的发布清单：{e.Message}"); }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException) { }
        return null;
    })];

    private async Task<string> Text(string address, CancellationToken cancel)
    {
        using var response = await http.Get(address, null, cancel).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw Web.Refused(response.StatusCode);
        await using var body = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
        var (buffer, length) = (new byte[LongestText], 0);
        while (await Web.Read(body, buffer.AsMemory(length), cancel).ConfigureAwait(false) is > 0 and var count)
            if ((length += count) == buffer.Length) throw new IOException("答复太长"); // 镜像的出错页
        return Encoding.ASCII.GetString(buffer, 0, length);
    }
}
