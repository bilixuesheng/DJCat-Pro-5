using System.Text.Json.Nodes;
using DJCat.Core.Home;
using DJCat.Core.Settings;

namespace DJCat.Core.Schedule;

/// <summary>Shutdown Task：到点关机，或者先问一声（Shutdown Prompt）。</summary>
/// <param name="Prompts">先提醒；不然到点直接关。</param>
/// <param name="CanSkip">提醒里有没有「本次不关机」。</param>
/// <param name="WaitSeconds">提醒开着没人点，过多久自动关机。</param>
public sealed record ShutdownTask(string Name, TimeSpan Time, EquatableList<int> Weeks, bool Enabled, bool Prompts, string Title, string Message, bool CanSkip, int WaitSeconds)
    : ScheduledTask(Name, Time, Weeks, Enabled)
{
    public const int ShortestWait = 5, LongestWait = 300;
    public const string DefaultTitle = "Windows 即将关闭你的计算机", DefaultMessage = "若还有未进行的操作，可选择“等我1分钟”，则该弹窗1分钟后将再次提醒。";

    public override string Summary => $"关机时间：{TimeText}";

    public static ShutdownTask New(TimeSpan time) => new("", time, EveryDay, true, true, DefaultTitle, DefaultMessage, true, 30);

    public static ShutdownTask Read(JsonObject o)
    {
        var (name, time, weeks, hasTime) = ReadCommon(o);
        return new(name, time, weeks, hasTime && o.Flag("enabled"), On("notify"), Or("promptTitle", DefaultTitle), Or("promptMessage", DefaultMessage), On("allowSkip"), Math.Clamp(o.Whole("waitSeconds", 30), ShortestWait, LongestWait));

        bool On(string key) => o[key] is null || o.Flag(key);
        string Or(string key, string usual) => o.Text(key) is { Length: > 0 } text ? text : usual;
    }

    public JsonObject Write()
    {
        var o = WriteCommon();
        (o["notify"], o["promptTitle"], o["promptMessage"], o["allowSkip"], o["waitSeconds"]) = (Prompts, Title, Message, CanSkip, WaitSeconds);
        return o;
    }
}
