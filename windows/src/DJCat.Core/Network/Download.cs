using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace DJCat.Core.Network;

/// <param name="Total">不知道总大小时是 0。</param>
public readonly record struct DownloadProgress(long Received, long Total, long BytesPerSecond, int Connections);

/// <summary>
/// 下载一个文件：服务器支持时分段，先开 8 条连接，速度稳住了再加；全程 HTTPS。整个失败了默认重来三次。
/// 先写进 <c>.part</c>，核对过才换成 <paramref name="target"/>；失败或取消时两个都不留。
/// 分段和加速的做法来自 Ghost Downloader 3（GPL-3.0）。
/// </summary>
/// <param name="check">下完以后核对内容，不对就抛异常。</param>
/// <param name="limit">比这大的不下。</param>
/// <param name="sha256">小写的十六进制；null 是不核对。</param>
public sealed class Download(HttpClient http, string address, string target, Action<string> check, long limit = long.MaxValue, string? sha256 = null)
{
    public const int Connections = 8, MostConnections = 256;
    private const int ChunkSize = 64 * 1024, PieceAttempts = 3;
    private static readonly TimeSpan ReportEvery = TimeSpan.FromMilliseconds(50);

    /// <summary>所有下载加起来最多 64 条连接。</summary>
    private static readonly SemaphoreSlim Shared = new(64);
    internal SemaphoreSlim Slots { get; init; } = Shared;
    /// <summary>整个失败了再来几次。</summary>
    public int Retries { get; init; } = 3;
    internal TimeSpan RetryWait { get; init; } = TimeSpan.FromSeconds(1);

    private readonly string _partial = target + ".part";
    private long _received, _speed, _reported;
    private int _connections;

    /// <summary>在下载的线程上通知，最多每 50 毫秒一次；下完那一次一定通知。</summary>
    public event Action<DownloadProgress>? Progress;
    /// <summary>第几次重试、最多几次、为什么。</summary>
    public event Action<int, int, string>? Retrying;

    /// <exception cref="OperationCanceledException">取消了。</exception>
    /// <exception cref="Exception">重试完仍然失败，说明可以直接给人看。</exception>
    public Task Run(CancellationToken cancel) => Task.Run(async () =>
    {
        for (var retry = 1; ; retry++)
        {
            try
            {
                Prepare();
                await Attempt(cancel);
                return;
            }
            catch (Exception e)
            {
                Remove(_partial);
                Remove(target);
                cancel.ThrowIfCancellationRequested();
                if (retry > Retries) throw;
                Retrying?.Invoke(retry, Retries, e.Message);
            }
            await Task.Delay(RetryWait, cancel);
        }
    }, CancellationToken.None);

    private void Prepare()
    {
        (_received, _speed, _reported, _connections) = (0, 0, 0, 0);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Delete(_partial);
        File.Delete(target);
    }

    private static void Remove(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private async Task Attempt(CancellationToken cancel)
    {
        var (source, total, ranged) = await Probe(cancel);
        EnsureAllowed(total);
        if (!ranged || total == 0 || !await InPieces(source, total, cancel))
        {
            _received = 0;
            await InOneGo(source, total, cancel);
        }
        cancel.ThrowIfCancellationRequested();
        check(_partial);
        cancel.ThrowIfCancellationRequested();
        if (sha256 is not null)
        {
            await using var file = File.OpenRead(_partial);
            if (Convert.ToHexStringLower(await SHA256.HashDataAsync(file, cancel)) != sha256) throw new IOException("下载文件 SHA-256 校验失败");
        }
        File.Move(_partial, target);
    }

    /// <summary>
    /// 要第二个字节，看服务器会不会分段，顺便知道跳转到哪里、总共多大。后面直接找跳转到的地址，不再经过计下载次数的那一跳。
    /// </summary>
    private async Task<(string Source, long Total, bool Ranged)> Probe(CancellationToken cancel)
    {
        var second = await Ask(1);
        if (second.Ranged || second.Total > 1) return second;
        // 只有一个字节的文件没有第二个字节。
        var first = await Ask(0);
        return first.Ranged || second.Total == 0 ? first : second;

        async Task<(string Source, long Total, bool Ranged)> Ask(int index)
        {
            using var response = await http.Get(address, new(index, index), cancel);
            if (response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.PartialContent or HttpStatusCode.RequestedRangeNotSatisfiable)) throw Web.Refused(response.StatusCode);
            var (range, length) = (response.Content.Headers.ContentRange, response.StatusCode == HttpStatusCode.OK ? response.Content.Headers.ContentLength : null);
            return (response.RequestMessage?.RequestUri?.AbsoluteUri ?? address, range?.Length ?? length ?? 0, response.StatusCode == HttpStatusCode.PartialContent && range is not null);
        }
    }

    private async Task InOneGo(string source, long total, CancellationToken cancel)
    {
        _connections = 1;
        using var response = await http.Get(source, null, cancel);
        if (!response.IsSuccessStatusCode) throw Web.Refused(response.StatusCode);
        var length = response.Content.Headers.ContentLength ?? 0;
        EnsureAllowed(length);
        if (total == 0) total = length;
        await using (var body = await response.Content.ReadAsStreamAsync(cancel))
        await using (var file = File.Create(_partial))
        {
            var (buffer, watch) = (new byte[ChunkSize], Stopwatch.StartNew());
            while (await Web.Read(body, buffer, cancel) is > 0 and var count)
            {
                EnsureAllowed(_received + count);
                await file.WriteAsync(buffer.AsMemory(0, count), cancel);
                _received += count;
                _speed = (long)(_received / Math.Max(watch.Elapsed.TotalSeconds, 0.001));
                Report(total);
            }
        }
        EnsureComplete(total);
    }

    /// <summary>服务器其实不会分段时返回 false。</summary>
    private async Task<bool> InPieces(string source, long total, CancellationToken cancel)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        using var file = File.OpenHandle(_partial, FileMode.Create, FileAccess.Write, FileShare.Read, FileOptions.Asynchronous);
        RandomAccess.SetLength(file, total);
        var pieces = new Pieces(total, Connections);
        List<Task> working = [.. pieces.All.Select(p => Fetch(source, total, file, pieces, p, stop.Token))];
        var (acceleration, watch, before) = (new Acceleration(), Stopwatch.StartNew(), 0L);
        try
        {
            for (var second = 1; working.Count > 0;)
            {
                _connections = working.Count;
                var tick = Task.Delay(TimeSpan.FromSeconds(Math.Max(0, second - watch.Elapsed.TotalSeconds)), stop.Token);
                var done = await Task.WhenAny([.. working, tick]);
                await done;
                if (working.Remove(done) && pieces.Split() is { } rest) working.Add(Fetch(source, total, file, pieces, rest, stop.Token));
                if (watch.Elapsed.TotalSeconds < second) continue;
                second = (int)watch.Elapsed.TotalSeconds + 1;
                var received = Interlocked.Read(ref _received);
                (_speed, before) = (received - before, received);
                for (var more = acceleration.Sample(_speed, working.Count, watch.Elapsed.TotalSeconds); more > 0 && working.Count < MostConnections && Slots.CurrentCount > 0; more--)
                {
                    if (pieces.Split() is not { } share) break;
                    working.Add(Fetch(source, total, file, pieces, share, stop.Token));
                }
                Report(total);
            }
        }
        catch (NotSupportedException)
        {
            cancel.ThrowIfCancellationRequested();
            return false;
        }
        finally
        {
            // 都停下来才能放开文件。
            stop.Cancel();
            await Task.WhenAll(working).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        EnsureComplete(total);
        return true;
    }

    /// <exception cref="NotSupportedException">服务器没有照要的那一段给。</exception>
    private async Task Fetch(string source, long total, SafeFileHandle file, Pieces pieces, Piece piece, CancellationToken stop)
    {
        await Slots.WaitAsync(stop);
        try
        {
            var buffer = new byte[ChunkSize];
            for (var attempt = 1; ; attempt++)
            {
                var (from, to) = pieces.Rest(piece);
                if (from > to) return;
                try
                {
                    using var response = await http.Get(source, new(from, to), stop);
                    var headers = response.Content.Headers;
                    if (response.StatusCode is >= HttpStatusCode.BadRequest and var status) throw Web.Refused(status);
                    if (response.StatusCode != HttpStatusCode.PartialContent || headers.ContentRange?.From != from || headers.ContentEncoding.Any(e => e != "identity")) throw new NotSupportedException();
                    await using var body = await response.Content.ReadAsStreamAsync(stop);
                    while (await Web.Read(body, buffer, stop) is > 0 and var count)
                    {
                        var (at, share) = pieces.Take(piece, count);
                        await RandomAccess.WriteAsync(file, buffer.AsMemory(0, share), at, stop);
                        Interlocked.Add(ref _received, share);
                        Report(total);
                        if (share < count) return;
                    }
                    (from, to) = pieces.Rest(piece);
                    if (from > to) return;
                    if (attempt == PieceAttempts) throw new IOException("分段下载响应不完整");
                }
                catch (HttpRequestException e) when (attempt < PieceAttempts && (int?)e.StatusCode is not (400 or 401 or 403 or 404 or 405 or 410 or 451)) { }
                await Task.Delay(RetryWait, stop);
            }
        }
        finally
        {
            Slots.Release();
        }
    }

    private void Report(long total)
    {
        var (received, now, last) = (Interlocked.Read(ref _received), Stopwatch.GetTimestamp(), Interlocked.Read(ref _reported));
        if (received < total || total == 0)
        {
            if (last != 0 && Stopwatch.GetElapsedTime(last, now) < ReportEvery || Interlocked.CompareExchange(ref _reported, now, last) != last) return;
        }
        Progress?.Invoke(new(received, total, _speed, _connections));
    }

    private void EnsureAllowed(long size)
    {
        if (size > limit) throw new IOException("下载文件超过安全大小限制");
    }

    private void EnsureComplete(long total)
    {
        if (total > 0 && _received != total) throw new IOException($"下载大小不完整：应为 {total} 字节，实际 {_received} 字节");
    }
}
