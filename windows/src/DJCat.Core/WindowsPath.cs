namespace DJCat.Core;

/// <summary>不碰硬盘地比较 Windows 路径。</summary>
public static class WindowsPath
{
    /// <summary>同一个文件的不同写法对应同一个键：不分大小写和正反斜杠，去掉多余的 <c>.</c> 和 <c>..</c>。</summary>
    public static string Key(string path)
    {
        if (path.Length == 0) return "";
        var text = path.Replace('/', '\\').ToLowerInvariant();
        var root = text.StartsWith(@"\\") ? @"\\" : text is [_, ':', '\\', ..] ? text[..3] : text.StartsWith('\\') ? @"\" : "";
        List<string> parts = [];
        foreach (var part in text[root.Length..].Split('\\'))
        {
            if (part is "" or ".") continue;
            if (part != "..") parts.Add(part);
            else if (parts is [.., not ".."]) parts.RemoveAt(parts.Count - 1);
            else if (root.Length == 0) parts.Add(part);
        }
        return root + string.Join('\\', parts);
    }

    public static string NameOf(string path) => path[(path.LastIndexOfAny(['/', '\\']) + 1)..];

    /// <summary><paramref name="path"/> 就是 <paramref name="folder"/>，或者在它下面。</summary>
    public static bool IsUnder(string path, string folder) => (Key(path) + '\\').StartsWith(Key(folder).TrimEnd('\\') + '\\', StringComparison.Ordinal);
}
