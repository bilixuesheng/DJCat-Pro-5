using System.Text.Json.Nodes;
using DJCat.Core.Settings;

namespace DJCat.Core.Storage;

/// <summary>
/// Storage Migration：把整个 App Data Directory 搬到另一种存储模式的位置，照 Pro 5 的 <c>migrateAppData()</c>。
/// 在退出的最后、设置和日志都写完关掉以后做；之后谁也不能再往旧位置写，不然程序旁边又有了 <c>DJCatPro</c>，下次启动还是便携版。
/// </summary>
public static class StorageMigration
{
    public static void Run(DataFolder folder, string target)
    {
        if (folder.IsPortable)
        {
            CopyTo(folder.Root, target);
            RebaseSettings(target, folder.Root, target);
            // 新位置写好了才让出旧的：旧的还在，下次启动就仍是便携版。
            var backup = folder.Root + ".bak";
            for (var i = 2; Directory.Exists(backup); i++) backup = $"{folder.Root}.bak-{i}";
            Directory.Move(folder.Root, backup);
            return;
        }
        // 程序旁边一出现 DJCatPro 就算便携版，所以先写进别的名字，写完再换名。
        var staging = target + ".migrating";
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        try
        {
            CopyTo(folder.Root, staging);
            RebaseSettings(staging, folder.Root, target);
            Directory.Move(staging, target);
        }
        catch
        {
            try { Directory.Delete(staging, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    private static void CopyTo(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source)) File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
        foreach (var folder in Directory.EnumerateDirectories(source)) CopyTo(folder, Path.Combine(target, Path.GetFileName(folder)));
    }

    private static void RebaseSettings(string folder, string from, string to)
    {
        var path = Path.Combine(folder, "UserConfig.json");
        if (!File.Exists(path)) return;
        var settings = Rebase(JsonNode.Parse(File.ReadAllText(path)), from, to);
        File.WriteAllText(path + ".tmp", settings?.ToJsonString(SettingsFile.Format));
        File.Move(path + ".tmp", path, true);
    }

    /// <summary>
    /// 内容里位于 <paramref name="from"/> 下面的绝对路径换到 <paramref name="to"/> 下面，别的文字和别处的路径原样。
    /// 应用整体换安装位置时也用它。
    /// </summary>
    public static JsonNode? Rebase(JsonNode? value, string from, string to)
    {
        // 存下的路径可能是原样拼的，也可能是展开了短文件名和目录联接的，两种都认。
        string[] roots = [.. new[] { from, Resolve(Path.GetFullPath(from)) }.Distinct()];
        return Change(value);

        JsonNode? Change(JsonNode? node) => node switch
        {
            JsonObject o => new JsonObject(o.Select(p => KeyValuePair.Create(p.Key, Change(p.Value)))),
            JsonArray a => new JsonArray([.. a.Select(Change)]),
            JsonValue v when v.TryGetValue<string>(out var text) => Move(text),
            _ => node?.DeepClone(),
        };

        string Move(string text)
        {
            foreach (var root in roots)
                if (Same(text).StartsWith(Same(root), StringComparison.OrdinalIgnoreCase) && (text.Length == root.Length || Same(text)[root.Length] == Path.DirectorySeparatorChar))
                    return to + text[root.Length..];
            return text;
        }

        static string Same(string path) => path.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
    }

    private static string Resolve(string path)
    {
        if (Path.GetDirectoryName(path) is not { } parent) return path;
        var folder = Path.Combine(Resolve(parent), Path.GetFileName(path));
        return Directory.Exists(folder) && Directory.ResolveLinkTarget(folder, true) is { } real ? real.FullName : folder;
    }
}
