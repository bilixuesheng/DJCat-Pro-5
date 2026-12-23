using System.Collections.Concurrent;
using System.Text;

namespace DJCat.Core.Diagnostics;

/// <summary>
/// 按天一份的日志，文件见 <see cref="LogFiles"/>。
/// 由一个后台线程落盘；没有 <see cref="Open"/> 之前写的先攒着。写不进去就丢掉，日志不能让程序出错。
/// </summary>
public static class Log
{
    private static readonly BlockingCollection<(DateTime Time, string Line)> Queue = [];
    private static LogFiles _files = null!;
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

    public static void Open(LogFiles files)
    {
        _files = files;
        _writer = new Thread(Write) { IsBackground = true, Name = "Log" };
        _writer.Start();
    }

    /// <summary>写完攒着的再返回；之后的都丢掉。</summary>
    public static void Close()
    {
        Queue.CompleteAdding();
        _writer?.Join(TimeSpan.FromSeconds(2));
    }

    private static void Write()
    {
        _files.Adopt();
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
        var path = _files.PathFor(day);
        try
        {
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                _files.RemoveExpired(DateTime.UtcNow); // 每天写第一条时清一次，开着不关的电脑也清得到
            }
            File.AppendAllText(path, text);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
