using System.Text.RegularExpressions;
using DJCat.Core.Network;

namespace DJCat.Core.AppStore;

/// <summary>目录、清单和压缩包里写的名字、路径和网址都不可信，用之前先过这里。</summary>
internal static partial class SafeNames
{
    private static readonly HashSet<string> Reserved = ["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(1, 9).SelectMany(i => new[] { $"COM{i}", $"LPT{i}" })];
    /// <summary>能执行命令、打开本机文件或改系统设置的协议。</summary>
    private static readonly HashSet<string> Dangerous = ["cmd", "data", "file", "ftp", "http", "https", "javascript", "ms-settings", "powershell", "shell", "vbscript"];
    /// <summary>不等应用更新、直接照目录打开的协议。</summary>
    private const string LiveScheme = "classisland";

    /// <summary>一个应用在安装位置里占的文件夹名。</summary>
    public static bool IsInstallFolder(string name) => InstallFolder().IsMatch(name) && !IsUnusable(name);

    /// <summary>应用文件夹里的程序，拆成一层层的名字。</summary>
    public static string[] Program(string target)
    {
        var parts = target.Replace('\\', '/').Split('/');
        if (!target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || target.Contains(':') || parts.Any(p => p is "" or "." or ".." || p.IndexOfAny([.. "<>\"|?*"]) >= 0 || IsUnusable(p)))
            throw new StoreException("程序动作路径无效");
        return parts;
    }

    /// <summary>压缩包里的一项，拆成一层层的名字。</summary>
    public static string[] Entry(string name)
    {
        name = name.Replace('\\', '/');
        if (name.Length == 0 || name[0] == '/' || name is [var drive, ':', ..] && char.IsAsciiLetter(drive)) throw new StoreException("压缩包包含绝对路径");
        string[] parts = [.. name.Split('/').Where(p => p is not ("" or "."))];
        if (parts.Length == 0 || parts.Contains("..")) throw new StoreException("压缩包包含越界路径");
        if (parts.Any(p => p.Any(c => c < 32 || ":<>\"|?*".Contains(c)))) throw new StoreException("压缩包包含 Windows 非法文件名");
        return parts.Any(IsUnusable) ? throw new StoreException("压缩包包含保留文件名") : parts;
    }

    public static string Web(string target) => Network.Web.Https(target) ?? throw new StoreException("应用链接必须使用 HTTPS");

    public static string Protocol(string target) =>
        Scheme().Match(target) is { Success: true } m && !Dangerous.Contains(m.Groups[1].Value.ToLowerInvariant()) ? target : throw new StoreException("系统协议动作被拒绝");

    public static bool IsLiveProtocol(string target) => Scheme().Match(target).Groups[1].Value.Equals(LiveScheme, StringComparison.OrdinalIgnoreCase) && target.IndexOfAny(['\r', '\n', '\0']) < 0;

    /// <summary>Windows 不许用、或者会悄悄改掉的名字。</summary>
    private static bool IsUnusable(string name) => name[^1] is '.' or ' ' || Reserved.Contains(name.Split('.')[0].ToUpperInvariant());

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._ -]{0,63}$")] private static partial Regex InstallFolder();
    [GeneratedRegex("^([A-Za-z][A-Za-z0-9+.-]+):")] private static partial Regex Scheme();
}
