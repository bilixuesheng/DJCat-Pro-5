using DJCat.Core.Diagnostics;

namespace DJCat.Core.Storage;

/// <summary>复制整个文件夹，边抄边说抄了多少。都可能要等，在后台线程里调。</summary>
internal static class FolderCopy
{
    private const int Chunk = 1 << 20;

    public static long SizeOf(string folder) => new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true }).Sum(f => f.Length);

    public static long FreeSpace(string folder) => new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace;

    /// <param name="copied">又抄了多少字节。</param>
    /// <param name="check">每个文件和文件夹抄之前看一眼，不能抄的由它抛异常。</param>
    public static void Run(DirectoryInfo source, string target, Action<int> copied, CancellationToken cancel, Action<FileSystemInfo>? check = null)
    {
        Directory.CreateDirectory(target);
        foreach (var item in source.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0 }))
        {
            cancel.ThrowIfCancellationRequested();
            check?.Invoke(item);
            var to = Path.Combine(target, item.Name);
            if (item is DirectoryInfo folder)
            {
                Run(folder, to, copied, cancel, check);
                continue;
            }
            using (FileStream reader = new(item.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 1), writer = new(to, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1))
            {
                var buffer = new byte[(int)Math.Clamp(reader.Length, 1, Chunk)];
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

    /// <summary>删掉整个文件夹，返回它是不是已经不在了。Windows 不让删只读的文件，先去掉只读。</summary>
    public static bool Remove(string folder)
    {
        if (!Directory.Exists(folder)) return true;
        try
        {
            foreach (var item in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                if (item.Attributes.HasFlag(FileAttributes.ReadOnly)) item.Attributes &= ~FileAttributes.ReadOnly;
            Directory.Delete(folder, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn($"没能删掉 {folder}", e); }
        return !Directory.Exists(folder);
    }
}
