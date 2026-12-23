using System.Text.Json.Nodes;
using DJCat.Core.Settings;

namespace DJCat.Core.Storage;

/// <summary>
/// Storage Migration：把整个 App Data Directory 搬到另一种存储模式的位置。在退出的最后、设置和日志都写完关掉以后做；
/// 之后谁也不能再往旧位置写，不然程序旁边又有了 <c>DJCatPro</c>，下次启动还是便携版。
/// </summary>
/// <remarks>
/// 比 Pro 5 多做两件事：先抄进 <c>.migrating</c> 再换名，中途停下来两边都不变；新位置以前的数据整个让到 <c>.bak</c>，
/// Pro 5 是抄进去混在一起，早就卸掉的应用会跟着旧数据回来。
/// </remarks>
public static class StorageMigration
{
    /// <param name="copied">一共抄了多少字节。</param>
    /// <returns>原来的数据现在放在哪里。</returns>
    /// <exception cref="OperationCanceledException">半路取消，数据仍在原来的位置。</exception>
    public static string Run(DataFolder folder, string target, Action<long> copied, CancellationToken cancel)
    {
        if (folder.IsPortable) TryRename(folder.Root); // 抄完要给它改名：里面有文件开着就改不动，现在就说，不等抄完
        var staging = target + ".migrating";
        if (Directory.Exists(staging)) Directory.Delete(staging, true); // 上次断电留下的
        var (replaced, isMoved) = ((string?)null, false);
        try
        {
            var done = 0L;
            FolderCopy.Run(new(folder.Root), staging, count => copied(done += count), cancel);
            RebaseSettings(staging, folder.Root, target);
            if (Directory.Exists(target)) Directory.Move(target, replaced = Spare(target));
            Directory.Move(staging, target);
            isMoved = true;
            if (!folder.IsPortable) return folder.Root; // 程序旁边有了 DJCatPro，就不再看用户目录里的
            // 新位置写好了才让出旧的：旧的还在，下次启动就仍是便携版。
            var backup = Spare(folder.Root);
            Directory.Move(folder.Root, backup);
            return backup;
        }
        catch
        {
            FolderCopy.Remove(isMoved ? target : staging);
            if (replaced is not null && !Directory.Exists(target)) Directory.Move(replaced, target);
            throw;
        }
    }

    private static void TryRename(string folder)
    {
        var name = Spare(folder);
        Directory.Move(folder, name);
        Directory.Move(name, folder);
    }

    /// <summary>旁边一个还没用过的名字。</summary>
    private static string Spare(string folder)
    {
        var backup = folder + ".bak";
        for (var i = 2; Directory.Exists(backup); i++) backup = $"{folder}.bak-{i}";
        return backup;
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
