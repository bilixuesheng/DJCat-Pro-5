using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DJCat.Core.Diagnostics;
using DJCat.Core.Network;
using DJCat.Core.Settings;

namespace DJCat.Core.AI;

/// <summary>这台电脑的 Daily Quota。</summary>
/// <param name="Cost">现在整理一次扣几点。</param>
/// <param name="HasPeak">有没有双倍时段。</param>
public sealed record Quota(int Remaining, int Limit, int Cost, bool HasPeak)
{
    /// <summary>还没问到时先显示的上限。</summary>
    public const int DefaultLimit = 15;

    public const string PeakHours = "北京时间 9:00–12:00、14:00–18:00";

    public bool IsEnough => Remaining >= Cost;
}

/// <summary>整理完了，或者没整理成。</summary>
/// <param name="Text">图片已经换回原样的正文；没整理成是 null。</param>
/// <param name="Problem">没整理成的原因，可以直接给人看。</param>
/// <param name="Remaining">服务端说还剩几点；没听到回应是 null。</param>
public sealed record Conversion(string? Text, string? Problem, int? Remaining, int Cost);

/// <summary>
/// 服务端的 AI Markdown Conversion：每次启动报到、查额度、整理。接口、限制和说法与 Pro 5 相同。在界面线程上用，通知也在那里。
/// </summary>
/// <param name="machine">Machine Identity 的来源。</param>
/// <param name="picture">按正文里写的地址读一张图，压成服务端收的大小；读不到是 null。</param>
public sealed partial class AIMarkdown(HttpClient http, string root, Func<string> machine, AIMarkdownSettings settings, Func<string, CancellationToken, Task<byte[]?>> picture)
{
    /// <summary>自定义风格最多几个字。</summary>
    public const int LongestStyle = 4000;

    // 开机自启时网络常常还没通：报到没成功就隔一阵再试，越来越疏，之后每 10 分钟一次。
    private static readonly int[] Retries = [30, 60, 120, 300, 600];
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10), ThinkingPatience = TimeSpan.FromSeconds(120);
    private readonly string _root = root.TrimEnd('/') + "/ai/markdown";

    /// <summary>
    /// 告诉服务端这台电脑又打开了一次，拿到 Machine Code；直到成功为止。已经有 Machine Code 也报：服务端靠它记 Last Seen。
    /// </summary>
    public async Task Register(TimeProvider time, CancellationToken cancel)
    {
        for (var attempt = 0; !await Try(); attempt++)
        {
            var wait = Retries[Math.Min(attempt, Retries.Length - 1)];
            Log.Info($"向服务器报到失败，{wait} 秒后重试");
            await Task.Delay(TimeSpan.FromSeconds(wait), time, cancel);
        }

        async Task<bool> Try()
        {
            try
            {
                using var response = await http.Post(_root + "/register", new JsonObject { ["machine_id"] = machine() }, Patience, cancel);
                return await Answer(response, cancel) is { } answer && Remember(answer);
            }
            catch (Exception e) when (e is HttpRequestException or IOException) { return false; }
        }
    }

    /// <summary>问一次额度；问不到是 null。</summary>
    public async Task<Quota?> AskQuota(CancellationToken cancel = default)
    {
        try
        {
            using var response = await http.Get($"{_root}/quota?machine_id={machine()}", null, cancel);
            if (await Answer(response, cancel) is not { } answer || Number(answer["remaining"]) is not { } remaining || Number(answer["limit"]) is not { } limit) return null;
            Remember(answer);
            return new(remaining, limit, Number(answer["cost"]) ?? 1, answer["peak_enabled"] is not JsonValue peak || !peak.TryGetValue(out bool on) || on);
        }
        catch (Exception e) when (e is HttpRequestException or IOException) { return null; }
    }

    /// <summary>整理一篇正文，图片一起发过去。</summary>
    /// <param name="received">收到一段就通知；这时图片还是标记。</param>
    /// <exception cref="OperationCanceledException">取消了。</exception>
    public async Task<Conversion> Convert(string text, Action<string> received, CancellationToken cancel)
    {
        var markers = new ImageMarkers(text);
        var (remaining, cost, result) = ((int?)null, 1, new StringBuilder());
        try
        {
            var body = new JsonObject { ["content"] = markers.Text, ["machine_id"] = machine() };
            if (settings.CustomStyleEnabled.Value && settings.CustomStyle.Value.Trim() is { Length: > 0 } style) body["custom_style"] = style;
            if (await Task.Run(() => Attach(markers, cancel), cancel).WaitAsync(cancel) is { Count: > 0 } images) body["images"] = images;

            using var response = await http.Post(_root, body, ThinkingPatience, cancel);
            remaining = Header("X-RateLimit-Remaining");
            cost = Header("X-RateLimit-Cost") ?? cost;
            if (!response.IsSuccessStatusCode) return Failed(await Refusal(response, cancel));
            await foreach (var piece in Pieces(response, cancel))
            {
                cancel.ThrowIfCancellationRequested(); // 已经收下的几行读的时候不看有没有取消
                result.Append(piece);
                received(piece);
            }
            return string.IsNullOrWhiteSpace(result.ToString()) ? Failed("AI 没有返回内容，请重试。") : new(markers.Restore(result.ToString()), null, remaining, cost);

            int? Header(string name) => response.Headers.TryGetValues(name, out var values) && int.TryParse(values.First(), out var number) ? number : null;
        }
        catch (AIMarkdownException e) { return Failed(e.Message); }
        // 一个回应都没收到：可能是服务器离线，也可能是这台电脑自己没网。
        catch (HttpRequestException) { return Failed("无法连接电教猫 Pro 服务器。请先检查这台电脑的网络；网络正常时，可能是服务器暂时离线。"); }
        catch (IOException e) { return Failed(e.Reason()); }

        Conversion Failed(string problem) => new(null, problem, remaining, cost);
    }

    /// <summary>读图和压缩可能要好几秒，在后台做。读不到的只发标记。</summary>
    private async Task<JsonArray> Attach(ImageMarkers markers, CancellationToken cancel)
    {
        var images = new JsonArray();
        foreach (var (marker, source) in markers.Pictures.Take(ImageMarkers.Most))
        {
            cancel.ThrowIfCancellationRequested();
            if (source.Length > 0 && await picture(source, cancel).ConfigureAwait(false) is { } data) images.Add(new JsonObject { ["marker"] = marker, ["data"] = System.Convert.ToBase64String(data) });
        }
        return images;
    }

    /// <summary>
    /// 该怪谁只有服务端知道（它看得到模型那边怎么回的），所以有它写的原因就照原样显示。它的错误都带 JSON；拿不到的 5xx 是前面的反向代理在替已经挂掉的服务端回话。
    /// </summary>
    private static async Task<string> Refusal(HttpResponseMessage response, CancellationToken cancel)
    {
        if (await Json(response, cancel) is { } answer && answer["message"] is JsonValue value && value.TryGetValue(out string? message) && message.Length > 0) return message;
        return response.StatusCode is HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout
            ? "电教猫 Pro 基础服务器已离线，请等待修复。"
            : $"AI 服务暂时不可用（{(int)response.StatusCode}）";
    }

    /// <summary>流式回应里一段段的文字；没有好好结束就抛异常。</summary>
    private static async IAsyncEnumerable<string> Pieces(HttpResponseMessage response, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancel)
    {
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancel), Encoding.UTF8);
        var finished = false;
        while (await Web.Watch(c => reader.ReadLineAsync(c).AsTask(), ThinkingPatience, cancel) is { } line)
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var data = line[5..].Trim();
            if (data == "[DONE]")
            {
                if (finished) yield break;
                break;
            }
            string? reason, text;
            try
            {
                if (JsonNode.Parse(data)?["choices"] is not JsonArray { Count: > 0 } choices) continue;
                (reason, text) = ((string?)choices[0]?["finish_reason"], (string?)choices[0]?["delta"]?["content"]);
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException) { throw new AIMarkdownException("AI 服务返回的内容读不懂，请重试。"); }
            if (reason == "length") throw new AIMarkdownException("AI 输出过长，请缩短输入后重试。");
            if (reason is not (null or "stop")) throw new AIMarkdownException("AI 整理未正常完成，请重试。");
            finished |= reason == "stop";
            if (!string.IsNullOrEmpty(text)) yield return text;
        }
        throw new AIMarkdownException("AI 服务流式响应未正常结束，请重试。");
    }

    /// <summary>成功的回应里的 JSON；失败或不是 JSON 是 null。</summary>
    private static async Task<JsonObject?> Answer(HttpResponseMessage response, CancellationToken cancel) => response.IsSuccessStatusCode ? await Json(response, cancel) : null;

    private static async Task<JsonObject?> Json(HttpResponseMessage response, CancellationToken cancel)
    {
        var text = await Web.Watch(response.Content.ReadAsStringAsync, Patience, cancel);
        try { return JsonNode.Parse(text) as JsonObject; }
        catch (JsonException) { return null; }
    }

    private static int? Number(JsonNode? node) => node is JsonValue value && value.TryGetValue(out int number) ? number : null;

    private bool Remember(JsonObject answer)
    {
        if (answer["machine_code"] is not JsonValue value || !value.TryGetValue(out string? code) || !MachineCode().IsMatch(code)) return false;
        settings.MachineCode.Value = code;
        return true;
    }

    [GeneratedRegex(@"^DJ-[0-9]{6,}\z")]
    private static partial Regex MachineCode();

    private sealed class AIMarkdownException(string message) : Exception(message);
}
