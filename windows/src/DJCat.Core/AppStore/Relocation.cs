using System.Text.Json.Nodes;
using DJCat.Core.Diagnostics;
using DJCat.Core.Home;
using DJCat.Core.Settings;

namespace DJCat.Core.AppStore;

/// <summary>应用没能搬过去，说明直接给人看。</summary>
/// <param name="isClean">假的时候新位置还留着没删掉的半成品，迁移记录要留到下次启动收拾。</param>
public sealed class RelocationException(string message, bool isClean = true, Exception? inner = null) : Exception(message, inner)
{
    public bool IsClean { get; } = isClean;
}

/// <summary>迁移记录：搬动之前写进设置，断电以后下次启动靠它收尾。格式与 Pro 5 相同。</summary>
public sealed record RelocationJournal(string Source, string Target, EquatableList<string> Folders, string Token)
{
    public static readonly Json None = new("{}");

    /// <summary>没有记录，或者读不懂，是 null。</summary>
    public static RelocationJournal? Read(Json json)
    {
        if (json.Node() is not JsonObject o || o["folders"] is not JsonArray list) return null;
        string[] folders = [.. list.Select(f => f is JsonValue v && v.TryGetValue<string>(out var name) ? name : "")];
        var journal = new RelocationJournal(o.Text("source"), o.Text("target"), new(folders), o.Text("token"));
        return journal is { Source.Length: > 0, Target.Length: > 0 } && folders.All(f => f.Length > 0 && f is not ("." or "..") && f.IndexOfAny(['/', '\\']) < 0) ? journal : null;
    }

    public Json Write() => new(new JsonObject { ["source"] = Source, ["target"] = Target, ["folders"] = new JsonArray([.. Folders.Select(f => (JsonNode)f)]), ["token"] = Token }.ToJsonString());
}

/// <summary>
/// Application Relocation 的文件规则：全有或全无。同一个盘逐个改名，跨盘先复制进临时文件夹再改名；任何一步失败都撤回到旧位置。
/// 都可能要等，在后台线程里调。
/// </summary>
public static class Relocation
{
    private const int Chunk = 1 << 20;
    private static readonly StringComparison s_paths = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    // ---- 新位置能不能用 ----

    /// <summary>不能用的原因；能用是 null。默认位置只经「重置」回去，不走这里。</summary>
    /// <param name="own">电教猫的程序目录和数据目录：Client Update 会把整个程序目录换掉，清缓存会清空 AppStoreCache。</param>
    public static string? Problem(string target, string current, params string[] own)
    {
        if (target.StartsWith(@"\\", StringComparison.Ordinal) || target.StartsWith("//", StringComparison.Ordinal) || IsNetworkDrive(target)) return "不支持网络位置。";
        if (Path.GetPathRoot(Real(target)) == Real(target)) return "不能直接选择磁盘根目录，请在其中新建一个文件夹。";
        if (own.Any(o => IsWithin(target, o))) return "不能选择电教猫的程序目录或数据目录。";
        return IsWithin(target, current) || IsWithin(current, target) ? "不能选择当前位置，或当前位置里面、外面的文件夹。" : null;
    }

    /// <summary>这些系统文件夹不为普通用户取得修改权限，否则等于放开整片系统目录。</summary>
    public static bool IsSystem(string folder)
    {
        if (Environment.GetEnvironmentVariable("SystemRoot") is { Length: > 0 } windows && IsWithin(folder, windows)) return true;
        var users = Environment.GetEnvironmentVariable("PUBLIC") is { Length: > 0 } shared ? Path.GetDirectoryName(shared) : null;
        return new[] { "ProgramFiles", "ProgramFiles(x86)", "ProgramW6432", "ProgramData" }.Select(Environment.GetEnvironmentVariable).Append(users).Any(r => r is { Length: > 0 } && IsSame(folder, r));
    }

    /// <summary>在里面建、改名、删一个文件夹和文件，全成功才算能写。</summary>
    public static bool IsWritable(string folder)
    {
        string probe = Path.Combine(folder, $".djcat-write-test-{Guid.NewGuid():N}"), renamed = probe + "-renamed";
        try
        {
            Directory.CreateDirectory(probe);
            File.WriteAllBytes(Path.Combine(probe, "probe"), []);
            Directory.Move(probe, renamed);
            return true;
        }
        catch (Exception e) when (IsFileError(e)) { return false; }
        finally
        {
            Remove(probe);
            Remove(renamed);
        }
    }

    public static bool IsEmpty(string folder)
    {
        try { return !Directory.EnumerateFileSystemEntries(folder).Any(); }
        catch (DirectoryNotFoundException) { return true; }
        catch (Exception e) when (IsFileError(e)) { return false; }
    }

    public static bool IsSame(string first, string second) => Real(first).Equals(Real(second), s_paths);

    private static bool IsWithin(string path, string parent) => (Real(path) + Path.DirectorySeparatorChar).StartsWith(Path.TrimEndingDirectorySeparator(Real(parent)) + Path.DirectorySeparatorChar, s_paths);

    private static bool IsNetworkDrive(string path)
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).DriveType == DriveType.Network; }
        catch (Exception e) when (e is ArgumentException || IsFileError(e)) { return false; }
    }

    /// <summary>展开途中的符号链接和目录联接，换一种写法选同一个文件夹也认得出。</summary>
    private static string Real(string path)
    {
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (Path.GetDirectoryName(path) is not { } parent) return path;
        var folder = Path.Combine(Real(parent), Path.GetFileName(path));
        try { return Directory.Exists(folder) && Directory.ResolveLinkTarget(folder, true) is { } real ? Path.TrimEndingDirectorySeparator(real.FullName) : folder; }
        catch (Exception e) when (IsFileError(e)) { return folder; }
    }

    // ---- 要搬哪些 ----

    /// <summary>应用市场认得的应用文件夹；别的东西不搬。</summary>
    public static InstalledApp[] Applications(string location)
    {
        try { return [.. Directory.EnumerateDirectories(location).Where(d => SafeNames.IsInstallFolder(Path.GetFileName(d)) && !IsLink(new DirectoryInfo(d))).Order(StringComparer.OrdinalIgnoreCase).Select(ApplicationStore.Read).OfType<InstalledApp>()]; }
        catch (Exception e) when (IsFileError(e)) { return []; }
    }

    /// <summary>两边在不在同一个盘，也就是能不能直接改名过去。真的试一次：盘可以挂在文件夹上，看盘符看不出来。</summary>
    public static bool IsSameVolume(string source, string target)
    {
        string name = $".djcat-write-test-{Guid.NewGuid():N}", from = Path.Combine(source, name), to = Path.Combine(target, name);
        try
        {
            Directory.CreateDirectory(from);
            Directory.Move(from, to);
            return true;
        }
        catch (Exception e) when (IsFileError(e)) { return false; }
        finally
        {
            Remove(from);
            Remove(to);
        }
    }

    public static long SizeOf(string folder) => new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true }).Sum(f => f.Length);

    // ---- 搬 ----

    /// <summary>把 <paramref name="journal"/> 里的文件夹全部搬到新位置，旧的先留着；同一个盘时就是改名过去，没有旧的。</summary>
    /// <param name="total">一共多少字节；0 是同一个盘，直接改名。</param>
    /// <param name="progress">跨盘复制时报告已经复制的字节数。</param>
    /// <exception cref="RelocationException">没搬成，已经搬过去的撤回来了。</exception>
    public static void Move(RelocationJournal journal, long total, IAppHost host, Action<long> progress, CancellationToken cancel)
    {
        if (host.CloseUnder(journal.Source) is { Count: > 0 } left)
            throw new RelocationException($"有程序无法关闭：{Path.GetFileName(left[0].Program)}。{(left[0].IsElevated ? "它以管理员身份运行，" : "")}请手动退出后重试。");
        List<(string From, string To)> undo = []; // 失败时：从哪里改回哪里；要删掉的没有“哪里”
        try
        {
            if (total == 0)
            {
                foreach (var name in journal.Folders)
                {
                    cancel.ThrowIfCancellationRequested();
                    string from = Path.Combine(journal.Source, name), to = Path.Combine(journal.Target, name);
                    Directory.Move(from, to); // 已经有同名的会失败，不会盖掉
                    undo.Add((to, from));
                }
                return;
            }
            var done = 0L;
            foreach (var name in journal.Folders)
            {
                undo.Add((Staging(journal, name), ""));
                Copy(new(Path.Combine(journal.Source, name)), Staging(journal, name), count => progress(done += count), cancel);
            }
            foreach (var name in journal.Folders)
            {
                var to = Path.Combine(journal.Target, name);
                Directory.Move(Staging(journal, name), to);
                undo.Add((to, ""));
            }
        }
        catch (Exception e) when (IsFileError(e) || e is RelocationException or OperationCanceledException)
        {
            var clean = true;
            foreach (var (from, to) in Enumerable.Reverse(undo)) clean &= to.Length == 0 ? Remove(from) : TryMove(from, to);
            throw new RelocationException(Describe(e), clean, e);
        }
    }

    /// <summary>删掉旧位置里已经搬走的，返回删不掉的。新位置里没有的不删，宁可留着也不能把唯一的一份删掉。</summary>
    public static string[] RemoveOld(RelocationJournal journal) =>
        [.. journal.Folders.Where(f => Directory.Exists(Path.Combine(journal.Target, f))).Select(f => Path.Combine(journal.Source, f)).Where(old => !Remove(old))];

    /// <summary>
    /// 把上次搬到一半的收尾到其中一边：设置已经改成新位置的，删掉旧位置剩下的；否则退回旧位置。返回能不能扔掉记录；
    /// 旧位置暂时不在（U 盘没插）时留着，下次再试。
    /// </summary>
    public static bool Finish(RelocationJournal journal, bool isCommitted)
    {
        if (isCommitted) return !Directory.Exists(journal.Source) || RemoveOld(journal).Length == 0;
        if (!Directory.Exists(journal.Source)) return false;
        if (!Directory.Exists(journal.Target)) return journal.Folders.All(f => Directory.Exists(Path.Combine(journal.Source, f)));
        var done = true;
        foreach (var name in journal.Folders)
        {
            string old = Path.Combine(journal.Source, name), moved = Path.Combine(journal.Target, name);
            done &= Remove(Staging(journal, name));
            // 开始前查过新位置没有同名文件夹，这时在那里的只可能是搬过去的。
            if (Directory.Exists(old)) done &= Remove(moved);
            else if (Directory.Exists(moved)) done &= TryMove(moved, old);
        }
        return done;
    }

    private static string Staging(RelocationJournal journal, string name) => Path.Combine(journal.Target, $".{name}.relocating-{journal.Token}");

    private static void Copy(DirectoryInfo source, string target, Action<int> copied, CancellationToken cancel)
    {
        Directory.CreateDirectory(target);
        foreach (var item in source.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0 }))
        {
            cancel.ThrowIfCancellationRequested();
            if (IsLink(item)) throw new RelocationException($"应用文件夹里有链接，无法迁移：{item.FullName}。");
            var to = Path.Combine(target, item.Name);
            if (item is DirectoryInfo folder)
            {
                Copy(folder, to, copied, cancel);
                continue;
            }
            using (FileStream reader = new(item.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 1), writer = new(to, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1))
            {
                var buffer = new byte[Chunk];
                while (reader.Read(buffer) is > 0 and var count)
                {
                    cancel.ThrowIfCancellationRequested();
                    writer.Write(buffer, 0, count);
                    copied(count);
                }
            }
            File.SetLastWriteTimeUtc(to, item.LastWriteTimeUtc);
            File.SetAttributes(to, item.Attributes);
        }
        Directory.SetLastWriteTimeUtc(target, source.LastWriteTimeUtc);
        new DirectoryInfo(target).Attributes = source.Attributes;
    }

    private static bool IsLink(FileSystemInfo item) => item.Attributes.HasFlag(FileAttributes.ReparsePoint) && item.LinkTarget is not null;

    private static bool TryMove(string from, string to)
    {
        try
        {
            Directory.Move(from, to);
            return true;
        }
        catch (Exception e) when (IsFileError(e))
        {
            Log.Warn($"没能把 {from} 移回 {to}", e);
            return false;
        }
    }

    /// <summary>删掉整个文件夹，返回它是不是已经不在了。Windows 不让删只读的文件，先去掉只读。</summary>
    private static bool Remove(string folder)
    {
        if (!Directory.Exists(folder)) return true;
        try
        {
            foreach (var item in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                if (item.Attributes.HasFlag(FileAttributes.ReadOnly)) item.Attributes &= ~FileAttributes.ReadOnly;
            Directory.Delete(folder, true);
        }
        catch (Exception e) when (IsFileError(e)) { Log.Warn($"没能删掉 {folder}", e); }
        return !Directory.Exists(folder);
    }

    private static string Describe(Exception e) => e switch
    {
        RelocationException => e.Message,
        OperationCanceledException => "迁移被中断。",
        _ when (e.HResult & 0xFFFF) is 39 or 112 => "新位置所在磁盘空间不足。", // ERROR_HANDLE_DISK_FULL、ERROR_DISK_FULL
        _ when (e.HResult & 0xFFFF) is 5 or 32 or 33 => "有文件正被其他程序占用。", // ERROR_ACCESS_DENIED（给开着文件的文件夹改名）、ERROR_SHARING_VIOLATION、ERROR_LOCK_VIOLATION
        _ => e.Reason().TrimEnd('。', '.') + "。",
    };

    private static bool IsFileError(Exception e) => e is IOException or UnauthorizedAccessException;
}
