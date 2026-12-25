using System.Text.RegularExpressions;

namespace DJCat.Core.Update;

/// <summary>Release List：一次发布里每个包的 SHA-256。</summary>
/// <param name="Version">从文件名里读。</param>
/// <param name="Text">原文，比两个来源给的是不是同一份。</param>
public sealed partial record ReleaseList(string Version, string Text, IReadOnlyDictionary<string, string> Sha256)
{
    internal const string Name = "SHA256SUMS.txt";

    /// <summary>完整的包。</summary>
    internal string Package => $"DJCat-Pro-v{Version}-Windows-x86_64.zip";

    /// <summary>只装着变了的文件的 ZIP。不叫 .zip：维护更新服务器的脚本认的是 Release 里的 ZIP，不能让它拿错。</summary>
    internal string Changes => $"Update-v{Version}-Windows-x86_64.pack";

    /// <exception cref="InvalidDataException">读不懂。</exception>
    internal static ReleaseList Read(string text)
    {
        var sums = Sums(text);
        return sums.Keys.Select(name => PackageName().Match(name)).Where(m => m.Success).ToArray() is [var package] ? new(package.Groups[1].Value, text, sums) : throw new InvalidDataException("清单里看不出是哪个版本");
    }

    /// <summary>每行一个小写的 SHA-256、两个空格和文件名。</summary>
    internal static Dictionary<string, string> Sums(string text)
    {
        var sums = new Dictionary<string, string>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (Line().Match(line) is not { Success: true } match) throw new InvalidDataException("清单的格式不对");
            sums[match.Groups[2].Value] = match.Groups[1].Value;
        }
        return sums;
    }

    [GeneratedRegex(@"^([0-9a-f]{64}) [ *](\S.*)$")] private static partial Regex Line();
    [GeneratedRegex(@"^DJCat-Pro-v([0-9][0-9A-Za-z.+-]*?)-Windows-x86_64\.zip$")] private static partial Regex PackageName();
}
