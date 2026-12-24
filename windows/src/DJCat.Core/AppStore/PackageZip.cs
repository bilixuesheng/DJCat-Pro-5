using System.IO.Compression;
using System.Text;

namespace DJCat.Core.AppStore;

/// <summary>应用的 ZIP 安装包：先核对整个目录，再解开。上限和规则与 Pro 5 相同。</summary>
public static class PackageZip
{
    public const long LargestPackage = 2L << 30;
    internal const long LargestExpanded = 8L << 30;
    internal const int MostFiles = 50_000, HighestRatio = 200;

    private static readonly uint[] CrcTable = [.. Enumerable.Range(0, 256).Select(i =>
    {
        var c = (uint)i;
        for (var bit = 0; bit < 8; bit++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    })];

    /// <exception cref="StoreException">不是 ZIP，或者里面有不安全的内容。</exception>
    public static void Check(string path)
    {
        using var archive = Open(path);
        Entries(archive);
    }

    /// <summary>解到 <paramref name="folder"/>；只有一个顶层文件夹时去掉这一层。</summary>
    /// <param name="progress">解到百分之几。</param>
    /// <exception cref="StoreException">不安全，或者内容对不上校验值。</exception>
    public static void Extract(string path, string folder, Action<int>? progress, CancellationToken cancel)
    {
        using var archive = Open(path);
        var entries = Entries(archive);
        var files = entries.Where(e => !IsFolder(e.Entry)).ToArray();
        var skip = files.Length > 0 && files.All(f => f.Parts.Length > 1 && f.Parts[0] == files[0].Parts[0]) ? 1 : 0;
        var (buffer, done, total) = (new byte[1 << 20], 0L, Math.Max(1, files.Sum(f => f.Entry.Length)));
        foreach (var (entry, parts) in entries)
        {
            cancel.ThrowIfCancellationRequested();
            if (parts.Length == skip) continue;
            var target = Path.Combine([folder, .. parts[skip..]]);
            Directory.CreateDirectory(IsFolder(entry) ? target : Path.GetDirectoryName(target)!);
            if (!IsFolder(entry)) Write(entry, target, buffer, count => progress?.Invoke((int)((done += count) * 100 / total)), cancel);
        }
    }

    /// <summary>.NET 解压时不核对 CRC，坏掉的安装包要自己拦下。</summary>
    private static void Write(ZipArchiveEntry entry, string target, byte[] buffer, Action<int> wrote, CancellationToken cancel)
    {
        var (crc, written) = (uint.MaxValue, 0L);
        try
        {
            using Stream source = entry.Open(), file = File.Create(target);
            while (source.Read(buffer) is > 0 and var count)
            {
                cancel.ThrowIfCancellationRequested();
                // 实际内容比写明的大：再解下去可能塞满磁盘。
                if ((written += count) > entry.Length) break;
                foreach (var b in buffer.AsSpan(0, count)) crc = CrcTable[(byte)(crc ^ b)] ^ (crc >> 8);
                file.Write(buffer, 0, count);
                wrote(count);
            }
        }
        catch (InvalidDataException e) { throw Broken(e); }
        if (written != entry.Length || ~crc != entry.Crc32) throw Broken(null);
    }

    /// <summary>没标明编码的文件名按 CP437 读，与 Python 的 zipfile 相同。</summary>
    private static ZipArchive Open(string path)
    {
        try { return ZipFile.Open(path, ZipArchiveMode.Read, CodePagesEncodingProvider.Instance.GetEncoding(437)); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { throw Broken(e); }
    }

    private static (ZipArchiveEntry Entry, string[] Parts)[] Entries(ZipArchive archive)
    {
        IReadOnlyList<ZipArchiveEntry> all;
        try { all = archive.Entries; }
        catch (InvalidDataException e) { throw Broken(e); }
        if (all.Count > MostFiles) throw new StoreException("压缩包文件数量过多");
        long compressed = all.Sum(e => e.CompressedLength), expanded = all.Sum(e => e.Length);
        if (compressed > LargestPackage || expanded > LargestExpanded) throw new StoreException("压缩包大小超过安全限制");
        if (compressed > 0 && expanded > compressed * HighestRatio) throw new StoreException("压缩包压缩比例异常");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return [.. all.Select(e =>
        {
            if ((e.ExternalAttributes >> 16 & 0xF000) == 0xA000) throw new StoreException("压缩包不允许包含符号链接");
            var parts = SafeNames.Entry(e.FullName);
            return seen.Add(string.Join('/', parts)) ? (e, parts) : throw new StoreException("压缩包包含大小写冲突的重复路径");
        })];
    }

    private static bool IsFolder(ZipArchiveEntry entry) => entry.FullName[^1] is '/' or '\\';

    private static StoreException Broken(Exception? inner) => new("下载文件不是有效的 ZIP 安装包", inner);
}
