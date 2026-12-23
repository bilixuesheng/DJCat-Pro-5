using System.Collections.Concurrent;
using System.Text;

namespace DJCat.Core.Diagnostics;

/// <summary>
/// 按天一份的日志，写在 App Data Directory 的 <c>Log</c> 里，文件名和 Pro 5 相同，保留 14 天。
/// 由一个后台线程落盘；没有 <see cref="Open"/> 之前写的先攒着。写不进去就丢掉，日志不能让程序出错。
/// </summary>
public static class Log
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(14);
    private const string Pattern = "djcatpro日志_*.log";

    private static readonly BlockingCollection<(DateTime Time, string Line)> Queue = [];
    private static string? _folder;
    private static Thread? _writer;

    public static void Info(string message) => Add("INFO", message, null);
    public static void Warn(string message, Exception? e = null) => Add("WARNING", message, e);
    public static void Error(string message, Exception? e = null) => Add("ERROR", message, e);

    private static void Add(string level, string message, Exception? e)
    {
        var now = DateTime.Now;
        if (Queue.IsAddingCompleted) return;
        try { Queue.Add((now, $"{now:yyyy-MM-dd HH:mm:ss.fff} | {level,-8} | {message}{(e is null ? "" : $"\n{e}")}\n")); }
        catch (InvalidOperationException) { } // 正好在退出
    }

    public static void Open(string folder)
    {
        _folder = folder;
        RemoveExpired(folder, DateTime.UtcNow);
        _writer = new Thread(Write) { IsBackground = true, Name = "Log" };
        _writer.Start();
    }

    /// <summary>写完攒着的再返回；之后的都丢掉。</summary>
    public static void Close()
    {
        Queue.CompleteAdding();
        _writer?.Join(TimeSpan.FromSeconds(2));
    }

    public static string PathFor(string folder, DateTime day) => Path.Combine(folder, $"djcatpro日志_{day:yyyy-MM-dd}.log");

    public static void RemoveExpired(string folder, DateTime utcNow)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var path in Directory.EnumerateFiles(folder, Pattern))
        {
            try { if (File.GetLastWriteTimeUtc(path) <= utcNow - Retention) File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void Write()
    {
        foreach (var (time, line) in Queue.GetConsumingEnumerable())
        {
            var text = new StringBuilder(line);
            // 攒着的一次写完，同一天的才放一起；跨零点的那条另写。
            var next = (Time: time, Line: "");
            var leftover = false;
            while (Queue.TryTake(out next))
            {
                if (next.Time.Date != time.Date) { leftover = true; break; }
                text.Append(next.Line);
            }
            Append(time, text.ToString());
            if (leftover) Append(next.Time, next.Line);
        }
    }

    private static void Append(DateTime day, string text)
    {
        try
        {
            Directory.CreateDirectory(_folder!);
            File.AppendAllText(PathFor(_folder!, day), text);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
