using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using DJCat.Core.Network;

namespace DJCat.Core.Speech;

/// <summary>一种在线音色。<paramref name="Id"/> 存进设置，<paramref name="Label"/> 给人看。</summary>
public sealed record Voice(string Id, string Label);

/// <summary>
/// Edge TTS：微软 Edge 浏览器“大声朗读”用的在线语音。没有公开的说明，做法照 edge-tts（https://github.com/rany2/edge-tts）。
/// 连不上、被拒绝或没收到声音都是 <see cref="HttpRequestException"/>。
/// </summary>
/// <param name="host">服务器；测试换成自己的。</param>
public sealed class EdgeSpeech(HttpClient http, TimeProvider time, string host = "https://speech.platform.bing.com")
{
    public const string AudioType = "audio/mpeg";
    private const string Path = "/consumer/speech/synthesize/readaloud", Token = "6A5AA1D4EAFF4E9FB37E23D68491D6F4", Version = "143.0.3650.75";
    private const int LongestPart = 4096;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10), Silence = TimeSpan.FromSeconds(60);
    private static readonly (string Name, string Value)[] Browser =
    [
        ("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/143.0.0.0 Safari/537.36 Edg/143.0.0.0"),
        ("Accept-Language", "en-US,en;q=0.9"),
    ];

    /// <summary>服务器只给英文的叫法，已知的几种换成中文；以后多出来的照它写。</summary>
    private static readonly Dictionary<string, string> Names = new()
    {
        ["zh-CN-XiaoxiaoNeural"] = "晓晓（普通话 · 女声，默认）", ["zh-CN-XiaoyiNeural"] = "晓伊（普通话 · 女声）", ["zh-CN-YunjianNeural"] = "云健（普通话 · 男声）", ["zh-CN-YunxiNeural"] = "云希（普通话 · 男声）",
        ["zh-CN-YunxiaNeural"] = "云夏（普通话 · 男声）", ["zh-CN-YunyangNeural"] = "云扬（普通话 · 男声）", ["zh-CN-liaoning-XiaobeiNeural"] = "晓北（东北话 · 女声）", ["zh-CN-shaanxi-XiaoniNeural"] = "晓妮（陕西话 · 女声）",
        ["zh-HK-HiuGaaiNeural"] = "晓佳（粤语 · 女声）", ["zh-HK-HiuMaanNeural"] = "晓曼（粤语 · 女声）", ["zh-HK-WanLungNeural"] = "云龙（粤语 · 男声）",
        ["zh-TW-HsiaoChenNeural"] = "晓臻（台湾国语 · 女声）", ["zh-TW-HsiaoYuNeural"] = "晓雨（台湾国语 · 女声）", ["zh-TW-YunJheNeural"] = "云哲（台湾国语 · 男声）",
    };

    private TimeSpan _skew; // 服务器的时间比这台电脑快多少；令牌按五分钟一段算，电脑时间不准会被拒绝
    private IReadOnlyList<Voice>? _voices;

    /// <summary>中文音色；问到过一次就记着，到退出为止。</summary>
    public async Task<IReadOnlyList<Voice>> ChineseVoices(CancellationToken cancel = default)
    {
        if (_voices is { } known) return known;
        for (var again = true; ; again = false)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{host}{Path}/voices/list?trustedclienttoken={Token}&{Pass()}");
            foreach (var (name, value) in Browser) request.Headers.TryAddWithoutValidation(name, value);
            request.Headers.Add("Cookie", Cookie());
            using var response = await Web.Watch(c => http.SendAsync(request, c), Silence, cancel).ConfigureAwait(false);
            if (again && response.StatusCode == HttpStatusCode.Forbidden && Adjust(response.Headers.Date)) continue;
            if (!response.IsSuccessStatusCode) throw Web.Refused(response.StatusCode);
            return _voices = Read(await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false));
        }
    }

    /// <summary>还没问到音色时，这一种怎么叫。</summary>
    public static string NameOf(string voice) => Names.GetValueOrDefault(voice, voice);

    /// <summary>说中文的，按地区和编号排。</summary>
    internal static IReadOnlyList<Voice> Read(string json) =>
        [.. (JsonNode.Parse(json) as JsonArray ?? []).OfType<JsonObject>()
            .Select(v => (Id: (string?)v["ShortName"] ?? "", Locale: (string?)v["Locale"] ?? "", Gender: (string?)v["Gender"], Name: ((string?)v["FriendlyName"])?.Trim()))
            .Where(v => v.Id.Length > 0 && v.Locale.StartsWith("zh-", StringComparison.OrdinalIgnoreCase)).DistinctBy(v => v.Id)
            .OrderBy(v => v.Locale, StringComparer.Ordinal).ThenBy(v => v.Id, StringComparer.Ordinal)
            .Select(v => new Voice(v.Id, Names.GetValueOrDefault(v.Id) ?? $"{(v.Name is { Length: > 0 } name ? name : v.Id)}（{v.Locale} · {(v.Gender == "Female" ? "女声" : "男声")}）"))];

    /// <summary>把一段文字读成 MP3。</summary>
    public async Task<byte[]> Synthesize(string text, string voice, CancellationToken cancel)
    {
        using var sound = new MemoryStream();
        foreach (var part in Split(text))
        {
            try { await Speak(part, voice, sound, cancel).ConfigureAwait(false); }
            catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.Forbidden && Adjust(e.Data["Date"] as DateTimeOffset?)) { await Speak(part, voice, sound, cancel).ConfigureAwait(false); }
        }
        return sound.Length > 0 ? sound.ToArray() : throw new HttpRequestException("服务器没有返回声音");
    }

    private async Task Speak(string part, string voice, MemoryStream sound, CancellationToken cancel)
    {
        using var socket = new ClientWebSocket();
        socket.Options.CollectHttpResponseDetails = true;
        foreach (var (name, value) in (ReadOnlySpan<(string, string)>)[.. Browser, ("Pragma", "no-cache"), ("Cache-Control", "no-cache"), ("Origin", "chrome-extension://jdiccldimpdaibmpdkjnbmckianbfold"), ("Cookie", Cookie())]) socket.Options.SetRequestHeader(name, value);
        var address = new Uri($"ws{host[4..]}{Path}/edge/v1?TrustedClientToken={Token}&ConnectionId={Guid.NewGuid():N}&{Pass()}");
        try
        {
            await Watch(c => socket.ConnectAsync(address, c), Patience).ConfigureAwait(false);
            await Send($"X-Timestamp:{Stamp()}\r\nContent-Type:application/json; charset=utf-8\r\nPath:speech.config\r\n\r\n"
                + """{"context":{"synthesis":{"audio":{"metadataoptions":{"sentenceBoundaryEnabled":"false","wordBoundaryEnabled":"false"},"outputFormat":"audio-24khz-48kbitrate-mono-mp3"}}}}""" + "\r\n").ConfigureAwait(false);
            await Send($"X-RequestId:{Guid.NewGuid():N}\r\nContent-Type:application/ssml+xml\r\nX-Timestamp:{Stamp()}Z\r\nPath:ssml\r\n\r\n"
                + $"<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='en-US'><voice name='{Escape(voice)}'><prosody pitch='+0Hz' rate='+0%' volume='+0%'>{part}</prosody></voice></speak>").ConfigureAwait(false);
            await Receive().ConfigureAwait(false);
        }
        catch (WebSocketException e)
        {
            var refused = new HttpRequestException("在线语音服务拒绝了请求", e, socket.HttpStatusCode == 0 ? null : socket.HttpStatusCode);
            if (socket.HttpResponseHeaders?.TryGetValue("Date", out var dates) == true && DateTimeOffset.TryParse(dates.FirstOrDefault(), CultureInfo.InvariantCulture, out var date)) refused.Data["Date"] = (DateTimeOffset?)date;
            throw refused;
        }

        Task Send(string message) => Watch(c => socket.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, true, c), Silence);

        Task Watch(Func<CancellationToken, Task> work, TimeSpan silence) => Web.Watch(async c =>
        {
            await work(c).ConfigureAwait(false);
            return true;
        }, silence, cancel);

        // 文字消息只看是不是结束了；二进制消息开头两个字节是说明有多长，说明后面是声音。
        async Task Receive()
        {
            var (buffer, message) = (new byte[16 << 10], new MemoryStream());
            while (true)
            {
                message.SetLength(0);
                ValueWebSocketReceiveResult got;
                do
                {
                    got = await Web.Watch(c => socket.ReceiveAsync(buffer.AsMemory(), c).AsTask(), Silence, cancel).ConfigureAwait(false);
                    message.Write(buffer, 0, got.Count);
                }
                while (!got.EndOfMessage);
                var body = message.GetBuffer().AsMemory(0, (int)message.Length);
                if (got.MessageType == WebSocketMessageType.Close) return;
                if (got.MessageType == WebSocketMessageType.Text)
                {
                    if (Encoding.UTF8.GetString(body.Span).Split("\r\n\r\n")[0].Contains("Path:turn.end")) return;
                    continue;
                }
                if (body.Length < 2 || BinaryPrimitives.ReadUInt16BigEndian(body.Span) + 2 is var start && start > body.Length) throw new HttpRequestException("在线语音服务的回应读不懂");
                if (Encoding.UTF8.GetString(body.Span[2..start]).Contains("Path:audio")) sound.Write(body.Span[start..]);
            }
        }
    }

    /// <summary>一次最多送 4096 字节：长的在句子之间断开，实在没有就在字与字之间。返回的已经转义好。</summary>
    internal static IEnumerable<string> Split(string text)
    {
        var part = new StringBuilder();
        var (size, breakAt) = (0, 0);
        foreach (var rune in text.EnumerateRunes())
        {
            var piece = Rune.IsControl(rune) && rune.Value is not ('\t' or '\n' or '\r') ? " " : Escape(rune.ToString()); // 控制字符服务器不收
            var bytes = Encoding.UTF8.GetByteCount(piece);
            if (size + bytes > LongestPart)
            {
                var at = breakAt > 0 ? breakAt : part.Length;
                if (part.ToString(0, at).Trim() is { Length: > 0 } ready) yield return ready;
                part.Remove(0, at);
                (size, breakAt) = (Encoding.UTF8.GetByteCount(part.ToString()), 0);
            }
            part.Append(piece);
            size += bytes;
            if ("。！？；，、.!?;, \n".Contains(rune.ToString()) && piece.Length == 1) breakAt = part.Length;
        }
        if (part.ToString().Trim() is { Length: > 0 } rest) yield return rest;
    }

    private static string Escape(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("'", "&apos;");

    private string Pass() => $"Sec-MS-GEC={Pass(time.GetUtcNow() + _skew)}&Sec-MS-GEC-Version=1-{Version}";

    /// <summary>通行令牌：五分钟一换。</summary>
    internal static string Pass(DateTimeOffset now)
    {
        var ticks = now.ToFileTime();
        return Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes($"{ticks - ticks % TimeSpan.FromMinutes(5).Ticks}{Token}")));
    }

    private bool Adjust(DateTimeOffset? server)
    {
        if (server is null) return false;
        _skew = server.Value - time.GetUtcNow();
        return true;
    }

    private static string Cookie() => $"muid={Convert.ToHexString(RandomNumberGenerator.GetBytes(16))};";

    private string Stamp() => time.GetUtcNow().ToString("ddd MMM dd yyyy HH:mm:ss", CultureInfo.InvariantCulture) + " GMT+0000 (Coordinated Universal Time)";
}
