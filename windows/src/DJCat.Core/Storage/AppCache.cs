using DJCat.Core.AppStore;
using DJCat.Core.Diagnostics;

namespace DJCat.Core.Storage;

/// <summary>Cache：应用图片、临时安装包，加上可以清掉的日志。设置和已安装的应用不在里面。</summary>
public sealed class AppCache(StoreSession store, ImageCache images, LogFiles logs)
{
    public long Size => images.Size() + logs.ClearableSize;

    /// <summary>现在不能清的原因；能清是 null。</summary>
    public string? Problem => store.IsTransferring ? "有应用正在下载或安装，请完成后再清理缓存" : null;

    /// <summary>要么全清，要么不清：有应用在下载，或者有文件删不掉，日志也留着。返回没清成的原因。</summary>
    public async Task<string?> Clear()
    {
        if (Problem is { } problem) return problem;
        try { await store.ClearImages(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return e.Reason(); }
        await Task.Run(logs.Clear);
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
