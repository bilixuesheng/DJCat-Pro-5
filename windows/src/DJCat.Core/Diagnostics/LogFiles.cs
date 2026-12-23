using DJCat.Core.Storage;

namespace DJCat.Core.Diagnostics;

/// <summary>
/// 日志文件：App Data Directory 的 <c>Log</c> 里每天一份，名字和 Pro 5 相同，保留 14 天。
/// 更新器留在程序旁边的 <c>updater.log</c>（它可能以管理员身份运行，找不准用户的数据目录）按同样的规则清。
/// </summary>
public sealed class LogFiles(DataFolder folder)
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(14);
    private const string Pattern = "djcatpro日志_*.log";

    private IEnumerable<FileInfo> Daily => Directory.Exists(folder.Logs) ? new DirectoryInfo(folder.Logs).EnumerateFiles(Pattern) : [];
    private IEnumerable<FileInfo> Updater => new FileInfo(Path.Combine(folder.App, "updater.log")) is { Exists: true } file ? [file] : [];

    /// <summary>可以清掉的：除了最新的一份，它还在写；大小也不算它，否则清完按钮仍亮着。</summary>
    private IEnumerable<FileInfo> Clearable => Daily.OrderByDescending(f => f.LastWriteTimeUtc).Skip(1).Concat(Updater);

    public string PathFor(DateTime day) => Path.Combine(folder.Logs, $"djcatpro日志_{day:yyyy-MM-dd}.log");

    public long ClearableSize => Clearable.Sum(f => f.Exists ? f.Length : 0);

    public void Clear() => Delete(Clearable);

    public void RemoveExpired(DateTime utcNow) => Delete(Daily.Concat(Updater).Where(f => f.LastWriteTimeUtc <= utcNow - Retention));

    /// <summary>很早的 Pro 5 把日志写在程序旁边的 <c>Log</c> 里，搬进来；同名的不覆盖。</summary>
    public void Adopt()
    {
        var old = new DirectoryInfo(Path.Combine(folder.App, "Log"));
        if (!old.Exists) return;
        try
        {
            Directory.CreateDirectory(folder.Logs);
            foreach (var file in old.GetFiles())
                if (Path.Combine(folder.Logs, file.Name) is var target && !File.Exists(target)) file.MoveTo(target);
            old.Delete(); // 还有东西时删不掉，留着
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static void Delete(IEnumerable<FileInfo> files)
    {
        foreach (var file in files.ToList())
        {
            try { file.Delete(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
