using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DJCat.Core.Settings;

namespace DJCat.Core.Home;

public enum ActionKind { Program, Shell, Url, Path, Wallpaper, Delay }

/// <summary>Home Action：Custom Home Card 和自动任务里的一步。一种动作只用得到其中几项，见 <see cref="Write"/>。</summary>
public sealed record HomeAction(string Id, ActionKind Kind)
{
    public const int LongestDelay = 86400;
    private static readonly string[] Names = ["program", "shell", "url", "path", "wallpaper", "delay"];
    private static readonly string[] Labels = ["直接启动程序", "执行 Shell 命令", "打开网页", "打开文件或文件夹", "设置壁纸", "等待"];
    private static readonly string[] Icons = ["APPLICATION", "COMMAND_PROMPT", "GLOBE", "FOLDER", "PHOTO", "STOP_WATCH"];
    /// <summary>Windows 能直接设为壁纸的格式。</summary>
    public static readonly string[] WallpaperTypes = [".jpg", ".jpeg", ".png", ".bmp"];

    public static string NewId() => Guid.NewGuid().ToString("N");

    /// <summary>程序、网页地址、文件或图片；Shell 命令也放在这里。</summary>
    public string Target { get; init; } = "";
    public string Arguments { get; init; } = "";
    public string WorkingDirectory { get; init; } = "";
    public bool Wait { get; init; }
    public bool ShowConsole { get; init; }
    public int Seconds { get; init; } = 1;

    public string Label => LabelOf(Kind);
    public static string LabelOf(ActionKind kind) => Labels[(int)kind];
    public static string IconOf(ActionKind kind) => Icons[(int)kind];

    /// <summary>列表里动作名字下面的一行。</summary>
    public string Detail => Kind switch
    {
        ActionKind.Delay => $"{Seconds} 秒",
        _ when Target.Length > 0 => Target,
        ActionKind.Program => "未设置程序",
        ActionKind.Shell => "未设置命令",
        ActionKind.Wallpaper => "未选择图片",
        _ => "未设置目标",
    };

    /// <summary>读不懂的动作是 null。</summary>
    public static HomeAction? Read(JsonNode? node)
    {
        if (node is not JsonObject o || Array.IndexOf(Names, o.Text("type").ToLowerInvariant()) is not (>= 0 and var kind)) return null;
        var action = new HomeAction(o.Text("id") is { Length: > 0 } id ? id : NewId(), (ActionKind)kind);
        return action.Kind switch
        {
            ActionKind.Program => action with { Target = o.Text("target"), Arguments = o.Text("arguments"), WorkingDirectory = o.Text("working_dir"), Wait = o.Flag("wait") },
            ActionKind.Shell => action with { Target = o.Text("command"), WorkingDirectory = o.Text("working_dir"), Wait = o.Flag("wait"), ShowConsole = o.Flag("show_console") },
            ActionKind.Delay => action with { Seconds = Math.Clamp(o.Whole("seconds", 1), 1, LongestDelay) },
            _ => action with { Target = o.Text("target") },
        };
    }

    /// <summary>一个 Action Sequence 里读得懂的动作，ID 保证不重复。</summary>
    public static EquatableList<HomeAction> ReadAll(JsonNode? node)
    {
        var seen = new HashSet<string>();
        return new((node as JsonArray ?? []).Select(Read).OfType<HomeAction>().Select(a => seen.Add(a.Id) ? a : a with { Id = NewId() }));
    }

    public JsonObject Write()
    {
        var o = new JsonObject { ["id"] = Id, ["type"] = Names[(int)Kind] };
        switch (Kind)
        {
            case ActionKind.Program:
                (o["target"], o["arguments"], o["working_dir"], o["wait"]) = (Target, Arguments, WorkingDirectory, Wait);
                break;
            case ActionKind.Shell:
                (o["command"], o["working_dir"], o["wait"], o["show_console"]) = (Target, WorkingDirectory, Wait, ShowConsole);
                break;
            case ActionKind.Delay:
                o["seconds"] = Seconds;
                break;
            default:
                o["target"] = Target;
                break;
        }
        return o;
    }

    /// <summary>这个动作还差什么；null 是可以执行。</summary>
    public string? Problem() => Kind switch
    {
        ActionKind.Program when Target.Length == 0 => "请输入程序或命令",
        ActionKind.Shell when Target.Length == 0 => "请输入 Shell 命令",
        ActionKind.Url when Target.Length == 0 => "请输入网页地址",
        ActionKind.Url when !IsWebAddress(Address) => "网页地址只支持 HTTP 或 HTTPS",
        ActionKind.Path when Target.Length == 0 => "请输入本地文件或文件夹",
        ActionKind.Wallpaper when Target.Length == 0 => "请选择壁纸图片",
        ActionKind.Wallpaper when !WallpaperTypes.Contains(System.IO.Path.GetExtension(Target).ToLowerInvariant()) => "壁纸只支持 JPG、PNG 或 BMP 图片",
        _ => null,
    };

    /// <summary>网页地址；没写协议的按 HTTPS。</summary>
    public string Address => Target.Contains("://") ? Target : "https://" + Target;

    private static bool IsWebAddress(string address)
    {
        var colon = address.IndexOf("://", StringComparison.Ordinal);
        return address[..colon].ToLowerInvariant() is "http" or "https" && address.IndexOfAny(['/', '?', '#'], colon + 3) != colon + 3 && address.Length > colon + 3
            && address.IndexOfAny(['\r', '\n', '\0']) < 0;
    }

    /// <summary>
    /// 把“参数”拆开，规则同 Pro 5（<c>QProcess.splitCommand</c>）：空格分开，双引号里的空格保留，连着三个双引号是一个双引号。
    /// 原样交给 Windows 的话，<c>"D:\资料\"</c> 末尾的反斜杠会把引号吃掉。
    /// </summary>
    public static List<string> SplitArguments(string text)
    {
        List<string> parts = [];
        var part = new StringBuilder();
        int quotes = 0;
        bool quoted = false;
        foreach (var c in text)
        {
            if (c == '"')
            {
                if (++quotes == 3) (quotes, _) = (0, part.Append(c));
                continue;
            }
            if (quotes == 1) quoted = !quoted;
            quotes = 0;
            if (quoted || !char.IsWhiteSpace(c)) part.Append(c);
            else if (part.Length > 0)
            {
                parts.Add(part.ToString());
                part.Clear();
            }
        }
        if (part.Length > 0) parts.Add(part.ToString());
        return parts;
    }
}

/// <summary>设置文件里的结构按 Pro 5 的读法取值：文字去掉两头空白，取不到就是空。</summary>
internal static class JsonReading
{
    public static string Text(this JsonObject o, string name) => o[name] is JsonValue v ? (v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : v.ToJsonString()).Trim() : "";
    public static bool Flag(this JsonObject o, string name) => o[name]?.GetValueKind() == JsonValueKind.True;
    public static int Whole(this JsonObject o, string name, int fallback) => o[name].Whole(fallback);
    public static int Whole(this JsonNode? node, int fallback) => node?.GetValueKind() switch
    {
        JsonValueKind.Number => (int)Math.Clamp(JsonNode.Parse(node.ToJsonString())!.GetValue<double>(), int.MinValue, int.MaxValue),
        JsonValueKind.String => int.TryParse(node.GetValue<string>(), out var n) ? n : fallback,
        _ => fallback,
    };
}
