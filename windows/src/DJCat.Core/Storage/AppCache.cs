using DJCat.Core.Diagnostics;

namespace DJCat.Core.Storage;

/// <summary>Cache：应用图片、临时安装包，加上可以清掉的日志。设置和已安装的应用不在里面。</summary>
public sealed class AppCache(DataFolder folder)
{
    private readonly LogFiles _logs = new(folder);

    /// <summary>应用市场记着上次自动清理的时间，不算缓存。</summary>
    public string SweepMarker { get; } = Path.Combine(folder.AppStoreCache, ".last-sweep");

    /// <summary>有没有应用正在下载或安装；应用市场接上自己的。</summary>
    public Func<bool> IsBusy { get; set; } = () => false;

    private IEnumerable<FileInfo> Files => Directory.Exists(folder.AppStoreCache)
        ? new DirectoryInfo(folder.AppStoreCache).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }).Where(f => f.FullName != SweepMarker)
        : [];

    public long Size => Files.Sum(f => f.Exists ? f.Length : 0) + _logs.ClearableSize;

    /// <summary>现在不能清的原因；能清是 null。</summary>
    public string? Problem => IsBusy() ? "有应用正在下载或安装，请完成后再清理缓存" : null;

    /// <summary>要么全清，要么不清：有应用在下载，或者有文件删不掉，日志也留着。返回没清成的原因。</summary>
    public string? Clear()
    {
        if (Problem is { } problem) return problem;
        try
        {
            foreach (var file in Files.ToList()) file.Delete();
            Directory.CreateDirectory(folder.AppStoreCache);
            File.WriteAllBytes(SweepMarker, []);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return e.Message; }
        _logs.Clear();
        return null;
    }

    /// <summary>给人看的大小，与 Pro 5 的写法相同。</summary>
    public static string Describe(long size)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        var (value, unit) = ((double)size, 0);
        for (; value >= 1024 && unit < units.Length - 1; unit++) value /= 1024;
        return unit == 0 ? $"{size} B" : $"{value:F1} {units[unit]}";
    }
}
