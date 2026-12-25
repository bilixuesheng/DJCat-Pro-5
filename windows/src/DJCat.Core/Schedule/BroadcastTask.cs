using System.Text.Json.Nodes;
using DJCat.Core.Home;
using DJCat.Core.Settings;

namespace DJCat.Core.Schedule;

/// <summary>播报的声音从哪来。</summary>
public enum BroadcastSource { Noon, Evening, ClassBell, SystemSpeech, EdgeSpeech, File }

/// <summary>Broadcast Task：到点播一段语音或音频。</summary>
/// <param name="Text">要朗读的文字。</param>
/// <param name="File">本地音频的路径。</param>
/// <param name="Volume">0–100。</param>
/// <param name="Voice">Edge TTS 的音色。</param>
public sealed record BroadcastTask(string Name, TimeSpan Time, EquatableList<int> Weeks, bool Enabled, BroadcastSource Source, string Text, string File, int Repeat, int Volume, string Voice)
    : ScheduledTask(Name, Time, Weeks, Enabled)
{
    public const string DefaultVoice = "zh-CN-XiaoxiaoNeural";
    public const int MostRepeats = 10;
    /// <summary>设置里存的和界面上显示的是同一个写法，顺序与 <see cref="BroadcastSource"/> 相同。</summary>
    public static readonly string[] SourceNames = ["预设: 12:30报时", "预设: 18:25报时", "预设: 上课铃", "系统TTS", "Edge TTS（需要联网）", "本地音频"];

    public static BroadcastTask New(TimeSpan time) => new("", time, EveryDay, true, BroadcastSource.Noon, "", "", 3, 100, DefaultVoice);

    public static BroadcastTask Read(JsonObject o)
    {
        var (name, time, weeks, hasTime) = ReadCommon(o);
        return new(name, time, weeks, hasTime && o.Flag("enabled"), Array.IndexOf(SourceNames, o.Text("type")) is >= 0 and var source ? (BroadcastSource)source : BroadcastSource.File,
            o.Text("content"), o.Text("file"), Math.Clamp(o.Whole("repeat", 1), 1, MostRepeats), Math.Clamp(o.Whole("volume", 100), 0, 100), o.Text("voice") is { Length: > 0 } voice ? voice : DefaultVoice);
    }

    public JsonObject Write()
    {
        var o = WriteCommon();
        (o["type"], o["content"], o["file"], o["repeat"], o["volume"], o["voice"]) = (SourceNames[(int)Source], Text, File, Repeat, Volume, Voice);
        return o;
    }
}
