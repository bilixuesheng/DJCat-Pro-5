using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using DJCat.Core.Speech;

namespace DJCat.Core.Tests;

public sealed class EdgeSpeechTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 23, 4, 33, 21, 500, TimeSpan.Zero);

    /// <summary>答案由 edge-tts 7 的 <c>DRM.generate_sec_ms_gec</c> 给出。</summary>
    [Fact]
    public void ThePassMatchesEdgeTts() => Assert.Equal("51915D33E74C1A5092903B82FCCCDA8D307EEBBE4F63EE40300A61F803B86D19", EdgeSpeech.Pass(Now));

    [Fact]
    public void OnlyChineseVoicesInOrderAndOnce()
    {
        var voices = EdgeSpeech.Read("""
            [{"ShortName": "zh-TW-YunJheNeural", "Locale": "zh-TW", "Gender": "Male", "FriendlyName": "x"}, {"ShortName": "en-US-AvaNeural", "Locale": "en-US", "Gender": "Female"},
             {"ShortName": "zh-CN-NewNeural", "Locale": "zh-CN", "Gender": "Female", "FriendlyName": " Microsoft New "}, {"ShortName": "zh-CN-NewNeural", "Locale": "zh-CN"}, {"Locale": "zh-CN"}, 3]
            """);
        Assert.Equal([new("zh-CN-NewNeural", "Microsoft New（zh-CN · 女声）"), new("zh-TW-YunJheNeural", "云哲（台湾国语 · 男声）")], voices);
    }

    [Fact]
    public void LongTextBreaksBetweenSentencesAndIsEscaped()
    {
        var sentence = new string('字', 99) + "。";
        var parts = EdgeSpeech.Split(string.Concat(Enumerable.Repeat(sentence, 30))).ToList();
        Assert.Equal(30 * 100, parts.Sum(p => p.Length));
        Assert.All(parts, p => Assert.True(Encoding.UTF8.GetByteCount(p) <= 4096 && p.EndsWith('。')));
        Assert.Equal(["a &amp; &lt;b&gt; &apos;  c"], EdgeSpeech.Split(" a & <b> ' \u0001c "));
        Assert.All(EdgeSpeech.Split(new string('字', 5000)), p => Assert.True(Encoding.UTF8.GetByteCount(p) <= 4096));
        Assert.Empty(EdgeSpeech.Split("  "));
    }

    [Fact]
    public async Task SpeakingCollectsTheSoundAndSurvivesAWrongClock()
    {
        using var server = new Server(refuseFirst: true);
        var speech = new EdgeSpeech(new HttpClient(), new FakeTime(Now - TimeSpan.FromHours(3)), server.Address);
        Assert.Equal("第一段第二段"u8.ToArray(), await speech.Synthesize("现在是<十二点>", "zh-CN-YunxiNeural", default));
        Assert.Contains($"Sec-MS-GEC={EdgeSpeech.Pass(Now)}&", server.Asked[^1]);
        Assert.Contains("<voice name='zh-CN-YunxiNeural'><prosody pitch='+0Hz' rate='+0%' volume='+0%'>现在是&lt;十二点&gt;</prosody>", server.Heard);
        Assert.Contains("audio-24khz-48kbitrate-mono-mp3", server.Heard);
    }

    [Fact]
    public async Task SilenceIsAFailure()
    {
        using var server = new Server(isSilent: true);
        await Assert.ThrowsAsync<HttpRequestException>(() => new EdgeSpeech(new HttpClient(), new FakeTime(Now), server.Address).Synthesize("你好", "zh-CN-YunxiNeural", default));
    }

    [Fact]
    public async Task NobodyThereIsAFailure()
    {
        using var free = new TcpListener(IPAddress.Loopback, 0);
        free.Start();
        var port = ((IPEndPoint)free.LocalEndpoint).Port;
        free.Stop();
        await Assert.ThrowsAsync<HttpRequestException>(() => new EdgeSpeech(new HttpClient(), new FakeTime(Now), $"http://localhost:{port}").Synthesize("你好", "zh-CN-YunxiNeural", default));
    }

    /// <summary>收两条消息，照服务器的样子分几条发回声音。</summary>
    private sealed class Server : IDisposable
    {
        private readonly HttpListener _listener = new();

        public Server(bool refuseFirst = false, bool isSilent = false)
        {
            using (var free = new TcpListener(IPAddress.Loopback, 0))
            {
                free.Start();
                Address = $"http://localhost:{((IPEndPoint)free.LocalEndpoint).Port}";
            }
            _listener.Prefixes.Add(Address + "/");
            _listener.Start();
            _ = Serve(refuseFirst, isSilent);
        }

        public string Address { get; }
        public List<string> Asked { get; } = [];
        public string Heard { get; private set; } = "";

        private async Task Serve(bool refuseFirst, bool isSilent)
        {
            while (true)
            {
                var context = await _listener.GetContextAsync();
                Asked.Add(context.Request.Url!.PathAndQuery);
                if (refuseFirst && Asked.Count == 1)
                {
                    context.Response.StatusCode = 403;
                    context.Response.Headers["Date"] = Now.ToString("R", CultureInfo.InvariantCulture);
                    context.Response.Close();
                    continue;
                }
                var socket = (await context.AcceptWebSocketAsync(null)).WebSocket;
                var buffer = new byte[64 << 10];
                for (var i = 0; i < 2; i++) Heard += Encoding.UTF8.GetString(buffer, 0, (await socket.ReceiveAsync(buffer.AsMemory(), default)).Count);
                await Text("X-RequestId:1\r\nPath:turn.start\r\n\r\n{}");
                if (!isSilent)
                {
                    await Sound("Content-Type:audio/mpeg\r\nPath:audio\r\n", "第一段"u8.ToArray());
                    await Sound("Content-Type:audio/mpeg\r\nPath:audio\r\n", "第二段"u8.ToArray());
                }
                await Sound("Path:audio\r\n", []);
                await Text("X-RequestId:1\r\nPath:turn.end\r\n\r\n{}");

                Task Text(string message) => socket.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, true, default);

                Task Sound(string head, byte[] sound) =>
                    socket.SendAsync((byte[])[(byte)(head.Length >> 8), (byte)head.Length, .. Encoding.ASCII.GetBytes(head), .. sound], WebSocketMessageType.Binary, true, default);
            }
        }

        public void Dispose() => _listener.Close();
    }
}
