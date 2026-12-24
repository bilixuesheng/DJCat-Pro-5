using System.Security.Cryptography;
using System.Text;
using DJCat.Core.Network;

namespace DJCat.Core.AppStore;

/// <summary>
/// 应用市场图片的缓存，与 Pro 5 共用一个文件夹和同一套文件名（网址的 SHA-256 加后缀，ICO 存成 PNG）。
/// 七天没用过的由 <see cref="Sweep"/> 清掉：用到时刷新修改时间。
/// </summary>
/// <param name="check">核对一张图能不能显示；第二个参数是真时它是 ICO，先换成 PNG。</param>
public sealed class ImageCache(string folder, HttpClient http, Func<string, bool, Task<bool>> check)
{
    public const long LargestFile = 20 << 20;
    public const int LongestSide = 8192, MostPixels = 20_000_000;
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);
    private static readonly HashSet<string> Extensions = [".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".svg", ".ico"];

    private readonly string _swept = Path.Combine(folder, ".last-sweep");
    private readonly Lock _lock = new(); // 往文件夹里放图和清空不同时做
    private CancellationTokenSource _clearing = new();

    /// <summary>图片在缓存里的位置，文件不一定在；网址不能用时是空的。</summary>
    public string PathOf(string address)
    {
        if (Web.Https(address) is not { } url) return "";
        var extension = Extension(url);
        return Path.Combine(folder, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url))) + (extension == ".ico" ? ".png" : Extensions.Contains(extension) ? extension : ".img"));
    }

    /// <summary>已经在缓存里的图，不下载也不核对；没有是空的。</summary>
    public string Cached(string address) => PathOf(address) is { Length: > 0 } path && File.Exists(path) ? path : "";

    /// <summary>缓存里有就核对一遍，坏的删掉重下；返回位置。</summary>
    /// <exception cref="Exception">下载失败、不是图片或太大。</exception>
    public async Task<string> Get(string address, CancellationToken cancel)
    {
        var path = PathOf(address);
        if (path.Length == 0) throw new StoreException("应用链接必须使用 HTTPS");
        CancellationToken cleared;
        lock (_lock) cleared = _clearing.Token;
        if (File.Exists(path) && await check(path, false).ConfigureAwait(false))
        {
            lock (_lock)
            {
                if (cleared.IsCancellationRequested) throw new StoreException("图片缓存已清理");
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
                return path;
            }
        }
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel, cleared);
        var temporary = $"{path}.{Guid.NewGuid():N}.part";
        try
        {
            Directory.CreateDirectory(folder);
            await Fetch(address, temporary, stop.Token).ConfigureAwait(false);
            if (!await check(temporary, Extension(address) == ".ico").ConfigureAwait(false)) throw new StoreException("下载内容不是有效图片");
            lock (_lock)
            {
                stop.Token.ThrowIfCancellationRequested();
                File.Move(temporary, path, true);
                return path;
            }
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw new StoreException("图片缓存已清理"); }
        finally
        {
            File.Delete(temporary);
        }
    }

    private async Task Fetch(string address, string path, CancellationToken cancel)
    {
        using var response = await http.Get(address.Trim(), null, cancel).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw Web.Refused(response.StatusCode);
        var size = response.Content.Headers.ContentLength ?? 0;
        await using var body = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
        await using var file = File.Create(path);
        var buffer = new byte[64 * 1024];
        for (var received = 0L; size <= LargestFile;)
        {
            var count = await Web.Read(body, buffer, cancel).ConfigureAwait(false);
            if (count == 0) return;
            size = Math.Max(size, received += count);
            await file.WriteAsync(buffer.AsMemory(0, count), cancel).ConfigureAwait(false);
        }
        throw new StoreException("图片超过 20MB，未写入缓存");
    }

    /// <summary>刷新一张图的修改时间，免得被清掉；图不在返回 false。</summary>
    public static bool Touch(string path)
    {
        try
        {
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    /// <summary>离上次满七天才做：删掉七天没用过的。</summary>
    public void Sweep(DateTime now)
    {
        if (now - File.GetLastWriteTimeUtc(_swept) < Lifetime) return;
        Delete(f => now - f.LastWriteTimeUtc > Lifetime);
    }

    /// <summary>清空，下载到一半的图也不再写进来。安装包也在这个文件夹里，有应用在下载或安装时不能调。</summary>
    public void Clear()
    {
        lock (_lock)
        {
            _clearing.Cancel();
            _clearing = new();
        }
        Delete(_ => true);
    }

    public long Size() => Files().Sum(f => f.Exists ? f.Length : 0);

    private void Delete(Func<FileInfo, bool> which)
    {
        Directory.CreateDirectory(folder);
        lock (_lock)
        {
            foreach (var file in Files().Where(which)) file.Delete();
            File.WriteAllBytes(_swept, []);
        }
    }

    private FileInfo[] Files() => Directory.Exists(folder) ? [.. new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Where(f => f.FullName != _swept)] : [];

    private static string Extension(string address) => Path.GetExtension(address.Trim().Split('?', '#')[0]).ToLowerInvariant();
}
