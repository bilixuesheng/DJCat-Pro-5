using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DJCat.Core.Home;
using DJCat.Core.Settings;

namespace DJCat.Core.Schedule;

/// <summary>
/// 换壁纸的任务换成哪张：固定的 <paramref name="Fixed"/>，或者按 <paramref name="Rotation"/> 轮换，两边各存各的。只记路径，不复制图片。
/// 轮换跟着图片走，不跟着列表里的位置（见 docs/adr/0013）。
/// </summary>
public sealed partial record WallpaperPlan(bool Rotates, string Fixed, EquatableList<string> Rotation)
{
    public static readonly WallpaperPlan None = new(false, "", new([]));

    public static bool IsPicture(string path) => HomeAction.WallpaperTypes.Contains(Path.GetExtension(WindowsPath.NameOf(path)).ToLowerInvariant());

    /// <summary>同一张图只留第一次出现的。</summary>
    public static IEnumerable<string> Distinct(IEnumerable<string> paths) => paths.Where(p => p.Length > 0).DistinctBy(WindowsPath.Key);

    /// <summary>这次轮到哪张：<paramref name="current"/> 后面下一张找得到的，最后一张之后回到第一张；一张都找不到是 null。</summary>
    /// <param name="successor">当前那张被移出列表时，从这张开始。</param>
    public string? Next(string current, string successor, Func<string, bool> exists)
    {
        var start = IndexOf(current) is >= 0 and var at ? at + 1 : Math.Max(0, IndexOf(successor));
        return Enumerable.Range(0, Rotation.Count).Select(i => Rotation[(start + i) % Rotation.Count]).FirstOrDefault(exists);
    }

    /// <summary>列表改成 <paramref name="paths"/> 时当前那张被移走了：原来排在它后面、还在的那张。没被移走或者后面没有了是 null。</summary>
    public string? SuccessorIn(IReadOnlyCollection<string> paths, string current)
    {
        var kept = paths.ToDictionary(WindowsPath.Key);
        return IndexOf(current) is >= 0 and var at && !kept.ContainsKey(WindowsPath.Key(current))
            ? Rotation.Skip(at + 1).Select(p => kept.GetValueOrDefault(WindowsPath.Key(p))).FirstOrDefault(p => p is not null)
            : null;
    }

    private int IndexOf(string path)
    {
        var key = WindowsPath.Key(path);
        return key.Length == 0 ? -1 : Rotation.Select(WindowsPath.Key).ToList().IndexOf(key);
    }

    /// <summary>卡片上的一句话。</summary>
    public string Describe(string current)
    {
        if (!Rotates) return $"固定 · {(Fixed.Length > 0 ? WindowsPath.NameOf(Fixed) : "未选择图片")}";
        if (Rotation.Count == 0) return "轮换 · 列表为空";
        if (current.Length == 0) return "轮换 · 尚未执行";
        return $"轮换{(IndexOf(current) is >= 0 and var at ? $" {at + 1}/{Rotation.Count}" : "")} · {WindowsPath.NameOf(current)}";
    }

    /// <summary>表单里轮换列表那一行：「12 张 · 当前 海边.jpg」。</summary>
    public string DescribeRotation(string current) =>
        Rotation.Count == 0 ? "还没有图片" : $"{Rotation.Count} 张{(IndexOf(current) >= 0 ? $" · 当前 {WindowsPath.NameOf(current)}" : "")}";

    /// <summary>为什么还不能用；能用是 null。</summary>
    public string? Problem(Func<string, bool> exists) => Rotates ? Rotation.Count == 0 ? "轮换列表里还没有图片" : null : ProblemWith(Fixed, exists);

    public static string? ProblemWith(string picture, Func<string, bool> exists) =>
        picture.Length == 0 ? "请选择壁纸图片" : !IsPicture(picture) ? "壁纸只支持 JPG、PNG 或 BMP 图片" : !exists(picture) ? "找不到这张图片" : null;

    /// <summary>文件夹里（含各层子文件夹）能当壁纸的图片，按路径自然排序：2.jpg 在 10.jpg 前面。隐藏的、系统的不要，也不跟着链接走。</summary>
    public static List<string> Scan(string folder, CancellationToken cancel)
    {
        List<string[]> found = [];
        Walk(folder, []);
        return [.. found.Order(NaturalOrder.Instance).Select(parts => Path.Combine([folder, .. parts]))];

        void Walk(string directory, string[] above)
        {
            var entries = new DirectoryInfo(directory).EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint });
            foreach (var entry in entries)
            {
                cancel.ThrowIfCancellationRequested();
                if (entry.Name.StartsWith('.')) continue;
                string[] parts = [.. above, entry.Name];
                if (entry is DirectoryInfo) Walk(entry.FullName, parts);
                else if (IsPicture(entry.Name)) found.Add(parts);
            }
        }
    }

    private sealed partial class NaturalOrder : IComparer<string[]>
    {
        public static readonly NaturalOrder Instance = new();

        public int Compare(string[]? a, string[]? b)
        {
            for (var i = 0; i < Math.Min(a!.Length, b!.Length); i++)
                if (Compare(a[i], b[i]) is not 0 and var order) return order;
            return a.Length - b.Length;
        }

        private static int Compare(string a, string b)
        {
            string[] x = Digits().Split(a), y = Digits().Split(b); // 单数项总是数字
            for (var i = 0; i < Math.Min(x.Length, y.Length); i++)
            {
                var (s, t) = i % 2 == 0 ? (x[i], y[i]) : (x[i].TrimStart('0'), y[i].TrimStart('0'));
                var order = i % 2 == 1 && s.Length != t.Length ? s.Length - t.Length : string.Compare(s, t, StringComparison.OrdinalIgnoreCase);
                if (order != 0) return order;
            }
            return x.Length != y.Length ? x.Length - y.Length : string.CompareOrdinal(a, b);
        }

        [GeneratedRegex(@"([0-9]+)")]
        private static partial Regex Digits();
    }

    internal static WallpaperPlan Read(JsonNode? node)
    {
        if (node is not JsonObject o) return None;
        return new(o.Text("mode").Equals("rotation", StringComparison.OrdinalIgnoreCase), TextOf(o["fixed"]), new(Distinct((o["rotation"] as JsonArray ?? []).Select(TextOf))));

        static string TextOf(JsonNode? n) => n?.GetValueKind() == JsonValueKind.String ? n.GetValue<string>().Trim() : "";
    }

    internal JsonObject Write() => new()
    {
        ["mode"] = Rotates ? "rotation" : "fixed", ["fixed"] = Fixed, ["rotation"] = new JsonArray([.. Rotation.Select(p => (JsonNode)p)]),
    };
}
