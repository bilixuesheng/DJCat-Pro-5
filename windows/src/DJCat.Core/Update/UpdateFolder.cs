using System.IO.Compression;
using System.Security.Cryptography;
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

    /// <summary>拼好的新版本。上次剩下的里面有正开着的 DLL 的硬链接，可能删不掉，所以每次换一个名字。</summary>
    public string Staged { get; private set; } = "";

    internal string Zip => Path.Combine(_folder, "DJCat-Pro.zip");
    internal static long Limit => LargestPackage;

    /// <summary>
    /// 照增量包里的 <c>files.txt</c> 在暂存目录里拼新版本：没变的用现在这份，变了的从包里解。
    /// </summary>
    /// <param name="link">让第二个路径也指到第一个文件。</param>
    /// <returns>新版本的全部文件，和还得从完整的包里解的；增量包里齐全时后一个是空的。</returns>
    internal (Dictionary<string, string> Files, List<string> Left) Assemble(Action<string, string> link, CancellationToken cancel)
    {
        Restart();
        using var archive = ZipFile.OpenRead(Zip);
        using var reader = new StreamReader((archive.GetEntry("files.txt") ?? throw new InvalidDataException("增量包里没有 files.txt")).Open());
        var files = ReleaseList.Sums(reader.ReadToEnd());
        if (files.Keys.FirstOrDefault(name => SafeNames.Entry(name)[0].ToLowerInvariant() is "djcatpro" or "updata") is { } own) throw new InvalidDataException($"文件清单里的路径不对：{own}");
        foreach (var name in (string[])[Client, Path.GetFileName(Updater)])
            if (!files.ContainsKey(name)) throw new InvalidDataException($"文件清单里没有 {name}");
        var changed = new List<string>();
        foreach (var (name, sha256) in files)
        {
            cancel.ThrowIfCancellationRequested();
            var (now, next) = (Path.Combine(app, name), Path.Combine(Staged, name));
            Directory.CreateDirectory(Path.GetDirectoryName(next)!);
            // 主程序不能用硬链接：反弹窗拦截会原地改写它的版本资源，留作备份的那份会一起变。
            if (name != Client && File.Exists(now) && Sha256(now) == sha256) link(now, next);
            else changed.Add(name);
        }
        if (changed.Any(name => archive.GetEntry(name) is null)) return (files, changed);
        Extract(archive, changed, cancel);
        return (files, []);
    }

    /// <summary>从完整的包里解出这些文件。</summary>
    internal void Extract(IEnumerable<string> names, CancellationToken cancel)
    {
        using var archive = ZipFile.OpenRead(Zip);
        Extract(archive, names, cancel);
    }

    private void Extract(ZipArchive archive, IEnumerable<string> names, CancellationToken cancel)
    {
        foreach (var name in names)
        {
            cancel.ThrowIfCancellationRequested();
            (archive.GetEntry(name) ?? throw new InvalidDataException($"更新包里没有 {name}")).ExtractToFile(Path.Combine(Staged, name));
        }
    }

    /// <summary>每个文件都对得上才算拼好；更新器会拿它整个换掉程序文件夹。</summary>
    internal void Verify(IReadOnlyDictionary<string, string> files, CancellationToken cancel)
    {
        foreach (var (name, sha256) in files)
        {
            cancel.ThrowIfCancellationRequested();
            if (Sha256(Path.Combine(Staged, name)) != sha256) throw new InvalidDataException($"拼出来的 {name} 不对");
        }
        DeleteZip();
    }

    private static string Sha256(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private void Restart() => Staged = Path.Combine(_folder, $"staging-{Guid.NewGuid().ToString("N")[..8]}");

    /// <summary>解到暂存目录；只有齐全的才留下来，更新器会拿它整个换掉程序文件夹。</summary>
    /// <param name="progress">解到百分之几。</param>
    /// <exception cref="StoreException">更新包坏了，或者里面不是电教猫。</exception>
    internal void Unpack(Action<int> progress, CancellationToken cancel)
    {
        Restart();
        PackageZip.Extract(Zip, Staged, progress, cancel);
        foreach (var name in (string[])[Client, Path.GetFileName(Updater)])
            if (!File.Exists(Path.Combine(Staged, name))) throw new StoreException($"更新包里没有 {name}");
        DeleteZip();
    }

    private void DeleteZip()
    {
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
