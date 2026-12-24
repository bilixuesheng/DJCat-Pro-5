using DJCat.Core.Diagnostics;
using DJCat.Core.Markdown;
using DJCat.Core.Storage;
using DJCat.Core.Time;

namespace DJCat.Core.Projection;

/// <summary>
/// Pasted Image：粘贴的图存在数据文件夹里，正文只写 <c>粘贴图片/20261129-1.png</c> 这样的短名字，换了存储模式也找得到。
/// 名字当场定下，文件在后台写。
/// </summary>
/// <param name="format">图片内容是哪种格式（扩展名，带点）；不是图片或显示不了的是 null。</param>
public sealed class PastedImages(DataFolder data, Clock clock, Func<string, CancellationToken, Task<byte[]>> fetch, Func<byte[], Task<string?>> format)
{
    private readonly HashSet<string> _taken = [];
    private readonly SemaphoreSlim _downloading = new(1);

    private static string ShortName(string name) => $"粘贴图片/{name}";

    /// <summary>存一张图，马上给出短名字。</summary>
    /// <param name="write">把图写进这个临时文件。</param>
    public string Save(string extension, Func<string, Task> write)
    {
        var name = Take(extension);
        Task.Run(async () =>
        {
            try { await Write(name, write); }
            catch (Exception e) { Log.Warn($"无法保存粘贴的图片 {name}", e); } // 投送时那里会显示找不到图片
        });
        return ShortName(name);
    }

    public string Copy(string path) => Save(Path.GetExtension(path), temporary => Task.Run(() =>
    {
        File.Copy(path, temporary);
        File.SetLastWriteTimeUtc(temporary, DateTime.UtcNow); // 不然带着原图的修改时间，Tidy 会当成以前存的
    }));

    /// <summary>下载网页上的图存下来；一张一张下，失败了是 null。</summary>
    public async Task<string?> Download(string url)
    {
        await _downloading.WaitAsync();
        try
        {
            return await Task.Run(async () =>
            {
                var content = await fetch(url, CancellationToken.None);
                if (await format(content) is not { } extension) return null;
                var name = Take(extension);
                await Write(name, temporary => File.WriteAllBytesAsync(temporary, content));
                return ShortName(name);
            });
        }
        catch (Exception e)
        {
            Log.Info($"粘贴的网页图片下载失败：{e.Reason()}");
            return null;
        }
        finally { _downloading.Release(); }
    }

    /// <summary>删掉 <paramref name="before"/> 以前存的、正文里不再用到的图。正文不作为草稿留着，重新启动后还用得着的只有上次投送里的。</summary>
    public void Tidy(string content, DateTime before)
    {
        if (!Directory.Exists(data.PastedImages)) return;
        foreach (var file in new DirectoryInfo(data.PastedImages).EnumerateFiles())
        {
            if (file.LastWriteTimeUtc >= before || content.Contains(ShortName(file.Name), StringComparison.Ordinal)) continue;
            try { file.Delete(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn($"无法删除不再使用的粘贴图片 {file.Name}", e); }
        }
    }

    private string Take(string extension)
    {
        extension = extension.ToLowerInvariant() is ".jpeg" ? ".jpg" : extension.ToLowerInvariant();
        var day = clock.Now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        lock (_taken)
        {
            for (var i = 1; ; i++)
                if ($"{day}-{i}{extension}" is var name && !File.Exists(Path.Combine(data.PastedImages, name)) && _taken.Add(name)) return name;
        }
    }

    /// <summary>先写成同一文件夹里的临时文件再改名：投送看到它就等一等，不会读到写了一半的图。</summary>
    private async Task Write(string name, Func<string, Task> write)
    {
        Directory.CreateDirectory(data.PastedImages);
        var temporary = Path.Combine(data.PastedImages, $".{name}.tmp");
        try
        {
            await write(temporary);
            File.Move(temporary, Path.Combine(data.PastedImages, name));
        }
        finally { File.Delete(temporary); }
    }
}
