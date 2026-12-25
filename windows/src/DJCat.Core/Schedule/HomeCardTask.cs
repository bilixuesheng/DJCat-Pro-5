using System.Text.Json.Nodes;
using DJCat.Core.Home;
using DJCat.Core.Settings;

namespace DJCat.Core.Schedule;

/// <summary>什么时候做：固定时间、软件行为、每隔一段时间，或者守着一个程序不让它关掉（Process Guard）。</summary>
public enum TaskTrigger { Time, Software, Interval, Guard }

/// <summary>做什么：一张主页卡片、自己的一串动作，或者换壁纸。</summary>
public enum TaskMode { Card, Actions, Wallpaper }

public enum SoftwareEvent { Start, SilentStart, Quit }

/// <summary>Home Card Task（自动任务）。换触发时机和任务类型时，各自填过的都留着。</summary>
public sealed record HomeCardTask(string Id, string Name, TimeSpan Time, EquatableList<int> Weeks, bool Enabled) : ScheduledTask(Name, Time, Weeks, Enabled)
{
    /// <summary>管理自动任务的那张主页卡片，它自己不能当目标。</summary>
    public const string Card = "自动任务";
    public const int LongestName = 40;
    public static readonly string[] TriggerNames = ["固定时间", "软件行为", "间隔时间", "进程守护"], ModeNames = ["已有卡片", "自定义", "更换壁纸"], EventNames = ["电教猫启动时", "电教猫开机静默启动时", "电教猫关闭时"];
    private static readonly string[] Triggers = ["time", "application", "interval", "guard"], Modes = ["existing", "custom", "wallpaper"], Events = ["startup", "silent-startup", "quit"];

    public TaskTrigger Trigger { get; init; }
    public SoftwareEvent Event { get; init; }
    public Interval Interval { get; init; } = new(1, IntervalUnit.Day, new(2000, 1, 1));
    public GuardedProgram Program { get; init; } = new("", "", "");
    public TaskMode Mode { get; init; }
    public string TargetKey { get; init; } = "";
    /// <summary>卡片没了以后还能说出它叫什么。</summary>
    public string TargetTitle { get; init; } = "";
    /// <summary>关掉目标，而不是打开；只有 Default Home Card 关得掉。</summary>
    public bool Closes { get; init; }
    public EquatableList<HomeAction> Actions { get; init; } = new([]);
    public WallpaperPlan Wallpaper { get; init; } = WallpaperPlan.None;

    public static HomeCardTask New(DateTime now) => new(HomeAction.NewId(), "", now.TimeOfDay, EveryDay, true) { Interval = new(1, IntervalUnit.Day, now.Date) };

    internal override object Identity => Id;
    internal override bool IsOn(DateTime day) => Trigger == TaskTrigger.Time && base.IsOn(day);

    /// <summary>「触发时间：08:00:00 · 关闭全屏投送」。</summary>
    /// <param name="current">轮换到的那张壁纸。</param>
    /// <param name="hasCard">目标卡片还在不在。</param>
    /// <param name="stopped">守护停了的原因。</param>
    public string Describe(DateTime now, string current, Func<string, bool> hasCard, GuardStop? stopped)
    {
        if (Trigger == TaskTrigger.Guard)
            return $"进程守护 · {(Program.Path.Length > 0 ? WindowsPath.NameOf(Program.Path) : "未选择程序")}{(stopped is null ? "" : $"（已停止：{stopped.Label}）")}";
        var when = Trigger switch { TaskTrigger.Software => EventNames[(int)Event], TaskTrigger.Interval => Interval.Describe(now), _ => $"触发时间：{TimeText}" };
        var card = TargetTitle.Length > 0 ? TargetTitle : TargetKey.Length > 0 ? TargetKey : "目标卡片";
        var what = Mode switch
        {
            TaskMode.Actions => $"自定义动作：{Actions.Count} 个",
            TaskMode.Wallpaper => Wallpaper.Describe(current),
            _ => $"{(Closes ? "关闭" : "")}{card}{(hasCard(TargetKey) ? "" : "（已失效）")}",
        };
        return $"{when} · {what}";
    }

    /// <summary>可以当目标的主页卡片和它在下拉框里的叫法：不是默认的注明来源，重名的编号。</summary>
    public static List<(HomeCard Card, string Label)> Targets(IEnumerable<HomeCard> cards)
    {
        var all = cards.Where(c => c.Key != Card).Select(c => (Card: c, Title: c.Title.Trim() is { Length: > 0 } title ? title : c.Key)).ToList();
        return [.. all.Select(c =>
        {
            var alike = all.Where(o => o.Title == c.Title && o.Card.Source == c.Card.Source).ToList();
            var source = c.Card.Source switch { HomeCardSource.Custom => "自定义", HomeCardSource.Application => "应用", _ => "" };
            if (alike.Count > 1) source = $"{source} {alike.IndexOf(c) + 1}".Trim();
            return (c.Card, source.Length > 0 ? $"{c.Title}（{source}）" : c.Title);
        })];
    }

    public static HomeCardTask Read(JsonObject o)
    {
        var (name, time, weeks, valid) = ReadCommon(o);
        var trigger = Pick<TaskTrigger>(Triggers, o.Text("trigger"));
        return new(o.Text("id") is { Length: > 0 } id ? id : HomeAction.NewId(), Cut(name), time, weeks, (valid || trigger != TaskTrigger.Time) && (o["enabled"] is null || o.Flag("enabled")))
        {
            Trigger = trigger, Event = Pick<SoftwareEvent>(Events, o.Text("event")), Interval = Interval.Read(o), Program = GuardedProgram.Read(o["program"]),
            Mode = Pick<TaskMode>(Modes, o.Text("mode")), TargetKey = o.Text("targetKey"), TargetTitle = Cut(o.Text("targetTitle")), Closes = o.Text("operation").Equals("close", StringComparison.OrdinalIgnoreCase),
            Actions = HomeAction.ReadAll(o["actions"]), Wallpaper = WallpaperPlan.Read(o["wallpaper"]),
        };

        static T Pick<T>(string[] names, string text) where T : struct, Enum => Enum.GetValues<T>()[Math.Max(0, Array.IndexOf(names, text.ToLowerInvariant()))];
    }

    public JsonObject Write()
    {
        var o = WriteCommon();
        (o["id"], o["trigger"], o["event"], o["mode"], o["operation"]) = (Id, Triggers[(int)Trigger], Events[(int)Event], Modes[(int)Mode], Closes ? "close" : "open");
        (o["targetKey"], o["targetTitle"], o["actions"], o["program"], o["wallpaper"]) = (TargetKey, TargetTitle, new JsonArray([.. Actions.Select(a => a.Write())]), Program.Write(), Wallpaper.Write());
        Interval.Write(o);
        return o;
    }

    /// <summary>设置里存着的任务；缺了的和重复的 ID 当场补上存回去，不然每读一次都是另一条，记不住它做到哪了。</summary>
    public static TaskList<HomeCardTask> ListOf(ScheduleSettings settings)
    {
        var seen = new HashSet<string>();
        if (settings.HomeCardTasks.Value.Node() is JsonArray stored)
        {
            var missing = stored.OfType<JsonObject>().Where(o => o.Text("id") is not { Length: > 0 } id || !seen.Add(id)).ToList();
            foreach (var o in missing) o["id"] = HomeAction.NewId();
            if (missing.Count > 0) settings.HomeCardTasks.Value = new(stored.ToJsonString());
        }
        return new(settings.HomeCardTasks, settings.HomeCardTasksEnabled, Read, t => t.Write());
    }

    private static string Cut(string text) => text.Length <= LongestName ? text : string.Concat(text.EnumerateRunes().Take(LongestName));
}

/// <summary>被守护的程序：不在了就用这些参数和工作目录重新打开。</summary>
public sealed record GuardedProgram(string Path, string Arguments, string Folder)
{
    /// <summary>环境变量换成实际的值。</summary>
    public string FullPath => Environment.ExpandEnvironmentVariables(Path);

    public bool IsSame(GuardedProgram other) => WindowsPath.Key(FullPath) == WindowsPath.Key(other.FullPath);

    /// <summary>为什么不能守护它；能就是 null。</summary>
    /// <param name="others">别的自动任务：同一个程序只能有一条守着。</param>
    public string? Problem(IEnumerable<HomeCardTask> others, Func<string, bool> exists) =>
        Path.Length == 0 ? "请选择要守护的程序"
        : !Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? "只能守护 .exe 程序；快捷方式可右键「打开文件所在的位置」找到它" // 快捷方式不是进程，看不出在不在运行
        : !exists(Path) ? "程序文件不存在"
        : others.Any(t => t.Trigger == TaskTrigger.Guard && t.Program.Path.Length > 0 && IsSame(t.Program)) ? "已有守护这个程序的自动任务" : null;

    internal static GuardedProgram Read(JsonNode? node) => node is JsonObject o ? new(o.Text("target"), o.Text("arguments"), o.Text("working_dir")) : new("", "", "");

    internal JsonObject Write() => new() { ["target"] = Path, ["arguments"] = Arguments, ["working_dir"] = Folder };
}
