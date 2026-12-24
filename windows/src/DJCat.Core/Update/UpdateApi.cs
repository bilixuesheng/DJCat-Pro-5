using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DJCat.Core.AppStore;
using DJCat.Core.Diagnostics;
using DJCat.Core.Network;

namespace DJCat.Core.Update;

/// <summary>可以更新到的一版。</summary>
/// <param name="Notes">更新日志，Markdown；没有是空的。</param>
/// <param name="Sha256">正式版的接口不给，是 null。</param>
public sealed record Release(string Version, string Notes, string Address, string? Sha256);

/// <summary>
/// 查有没有新版本。正式版的接口由宝塔脚本维护，包的地址固定；自己是预览版时也问 WinUI Preview 的接口，两边哪个新用哪个，
/// 所以预览版的用户在转正那天自己就回到正式版。
/// </summary>
/// <param name="root">服务端的根地址，平时是 <see cref="ServerApi.Root"/>。</param>
/// <param name="current">正在运行的版本。</param>
public sealed partial class UpdateApi(HttpClient http, string root, string current)
{
    internal const string Package = "https://updata.cn-nb1.rains3.com/DJCat-Pro.zip";
    private const int Attempts = 3;
    private readonly string _root = root.TrimEnd('/');

    internal TimeSpan RetryWait { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>比现在新的一版；已经是最新的是 null。</summary>
    /// <exception cref="HttpRequestException">问不到。</exception>
    /// <exception cref="IOException">回答读不懂。</exception>
    public async Task<Release?> Newer(CancellationToken cancel)
    {
        var preview = AppVersion.IsPreview(current) ? Preview(cancel) : Task.FromResult<Release?>(null);
        Release? official = null;
        try { official = await Official(cancel).ConfigureAwait(false); }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            if (await preview.ConfigureAwait(false) is null) throw;
        }
        var newest = await preview.ConfigureAwait(false) is { } p && (official is null || AppVersion.IsNewer(p.Version, official.Version)) ? p : official;
        return newest is not null && AppVersion.IsNewer(newest.Version, current) ? newest : null;
    }

    private async Task<Release> Official(CancellationToken cancel)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var answer = await Ask(_root, cancel).ConfigureAwait(false);
                return new(Version(answer) ?? throw new IOException("更新接口返回格式无效"), Notes(Unescape(Text(answer["update_note"]))), Package, null);
            }
            catch (Exception e) when (attempt < Attempts && e is HttpRequestException or IOException) { }
            await Task.Delay(RetryWait, cancel).ConfigureAwait(false);
        }
    }

    /// <summary>预览版那边出什么错都只当没有预览版。</summary>
    private async Task<Release?> Preview(CancellationToken cancel)
    {
        try
        {
            var answer = await Ask($"{_root}/app-store/client-preview", cancel).ConfigureAwait(false);
            if (Version(answer) is { } version && Web.Https(Text(answer["url"])) is { } address && Text(answer["sha256"]) is var sha && Sha256().IsMatch(sha)) return new(version, Notes(Text(answer["update_note"])), address, sha);
            Log.Warn("预览版的信息无效");
        }
        catch (Exception e) when (e is HttpRequestException or IOException) { Log.Info($"没有查到预览版：{e.Message}"); }
        return null;
    }

    private async Task<JsonObject> Ask(string address, CancellationToken cancel)
    {
        using var response = await http.Get(address, null, cancel).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw Web.Refused(response.StatusCode);
        try
        {
            if (JsonNode.Parse(await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false)) is JsonObject answer) return answer;
        }
        catch (JsonException) { }
        throw new IOException("更新接口返回格式无效");
    }

    private static string? Version(JsonObject answer) => Text(answer["latest_version"]).Trim().TrimStart('v', 'V') is { Length: > 0 } version && VersionLike().IsMatch(version) ? version : null;

    private static string Text(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : "";

    /// <summary>只留更新了什么：发版说明开头的版本号卡片上有了，分割线以后是下载表格和对比链接。</summary>
    private static string Notes(string body) => Title().Replace(body.Replace("\r\n", "\n"), "").Split("\n---\n")[0].Trim();

    /// <summary>正式版的日志是脚本拼的，换行和一部分汉字写成了转义。</summary>
    private static string Unescape(string notes) => Escaped().Replace(notes, m => ((char)Convert.ToInt32(m.Value[2..], 16)).ToString()).Replace("\\n", "\n");

    [GeneratedRegex("^[0-9]+(\\.[0-9]+)+([-+][0-9A-Za-z.+-]+)?$")] private static partial Regex VersionLike();
    [GeneratedRegex("^[0-9a-f]{64}$")] private static partial Regex Sha256();
    [GeneratedRegex(@"\A\s*## \[.*\n?")] private static partial Regex Title();
    [GeneratedRegex(@"\\u[0-9a-fA-F]{4}")] private static partial Regex Escaped();
}
