using System.Numerics;
using System.Text.RegularExpressions;

namespace DJCat.Core.AppStore;

/// <summary>版本号的先后，与 Pro 5 相同：<c>-kb…</c> 是正式版之后的补丁，别的后缀是正式版之前的预览。</summary>
public static partial class AppVersion
{
    /// <summary>有一边是空的就不算新。</summary>
    public static bool IsNewer(string candidate, string current) => candidate.Length > 0 && current.Length > 0 && Compare(candidate, current) > 0;

    /// <summary>正式版之前的预览。</summary>
    public static bool IsPreview(string version) => Key(version).Rank == 0;

    public static int Compare(string a, string b)
    {
        var ((coreA, rankA, suffixA), (coreB, rankB, suffixB)) = (Key(a), Key(b));
        return Compare(coreA, coreB) is not 0 and var core ? core : rankA != rankB ? rankA - rankB : Compare(suffixA, suffixB);
    }

    private static (string[] Core, int Rank, string[] Suffix) Key(string version)
    {
        version = version.Trim().ToLowerInvariant();
        if (version.StartsWith('v')) version = version[1..];
        version = version.Split('+')[0];
        if (version.Split('-', 2) is not [var core, .. var rest] || !Numbers().IsMatch(core)) return (Words(version), 1, []);
        var parts = core.Split('.').ToList();
        while (parts.Count > 1 && parts[^1].All(c => c == '0')) parts.RemoveAt(parts.Count - 1);
        return rest is [var suffix] ? ([.. parts], suffix.StartsWith("kb") ? 2 : 0, Words(suffix)) : ([.. parts], 1, []);
    }

    private static int Compare(string[] a, string[] b)
    {
        foreach (var (x, y) in a.Zip(b))
        {
            var (numberX, numberY) = (char.IsAsciiDigit(x[0]), char.IsAsciiDigit(y[0]));
            var order = numberX != numberY ? (numberX ? -1 : 1) : numberX ? BigInteger.Parse(x).CompareTo(BigInteger.Parse(y)) : string.CompareOrdinal(x, y);
            if (order != 0) return order;
        }
        return a.Length - b.Length;
    }

    private static string[] Words(string text) => [.. Word().Matches(text).Select(m => m.Value)];

    [GeneratedRegex(@"^[0-9]+(\.[0-9]+)*$")] private static partial Regex Numbers();
    [GeneratedRegex("[0-9]+|[a-z]+")] private static partial Regex Word();
}
