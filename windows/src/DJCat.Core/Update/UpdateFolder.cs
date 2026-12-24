using DJCat.Core.AppStore;
using DJCat.Core.Diagnostics;

namespace DJCat.Core.Update;

/// <summary>
/// 程序文件夹里和更新有关的几样东西，名字与 Pro 5 相同：<c>updater.exe</c> 由上一版留给下一版用。
/// 暂存目录放在程序文件夹里面，因为更新器靠改名换目录，隔着盘改不了。
/// </summary>
/// <param name="app">程序文件夹。</param>
public sealed class UpdateFolder(string app)
{
    private const string Client = "djcat.exe";
    private const long LargestPackage = 1L << 30;
    private readonly string _folder = Path.Combine(app, "Updata");

    public string App => app;
    public string Updater => Path.Combine(app, "updater.exe");
    public string Staged => Path.Combine(_folder, "staging");
    internal string Zip => Path.Combine(_folder, "DJCat-Pro.zip");
    internal static long Limit => LargestPackage;

    /// <summary>解到暂存目录；只有齐全的才留下来，更新器会拿它整个换掉程序文件夹。</summary>
    /// <param name="progress">解到百分之几。</param>
    /// <exception cref="StoreException">更新包坏了，或者里面不是电教猫。</exception>
    internal void Unpack(Action<int> progress, CancellationToken cancel)
    {
        Remove(Staged);
        PackageZip.Extract(Zip, Staged, progress, cancel);
        foreach (var name in (string[])[Client, Path.GetFileName(Updater)])
            if (!File.Exists(Path.Combine(Staged, name))) throw new StoreException($"更新包里没有 {name}");
        try { File.Delete(Zip); } // 已经解开了
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>删掉上次剩下的。删不掉的下次启动再删。</summary>
    public void Clear()
    {
        if (!Directory.Exists(_folder)) return;
        try { Remove(_folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("更新留下的文件暂时删不掉", e); }
    }

    /// <summary>更新器没换成时留下的原因，只说一次；没有失败过是 null。</summary>
    public string? TakeFailure()
    {
        var marker = Path.Combine(app, "update-failed.txt");
        if (!File.Exists(marker)) return null;
        try
        {
            var reason = File.ReadLines(marker).FirstOrDefault()?.Trim();
            File.Delete(marker);
            return reason is { Length: > 0 } ? reason : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warn("读不了更新失败的原因", e); // 删不掉还照说的话，每次启动都会说一遍
            return null;
        }
    }

    private static void Remove(string folder)
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }
}
