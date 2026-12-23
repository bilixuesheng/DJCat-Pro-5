namespace DJCat.Core.Network;

/// <summary>一次分段下载里的一段：从 <see cref="Position"/> 到 <see cref="End"/>（含）还没下。</summary>
public sealed class Piece(long start, long end)
{
    public long Start { get; } = start;
    public long Position { get; internal set; } = start;
    public long End { get; internal set; } = end;
    internal long Left => End - Position + 1;
}

/// <summary>整个文件怎么分段。先下完的连接去分走剩得最多的那一段的后一半。</summary>
public sealed class Pieces
{
    /// <summary>剩得比这还少就不值得再分。</summary>
    public const int SmallestShare = 64 * 1024;

    private readonly Lock _lock = new();
    private readonly List<Piece> _all = [];

    public Pieces(long total, int count)
    {
        count = (int)Math.Clamp(count, 1, total);
        var size = total / count;
        for (var i = 0; i < count; i++) _all.Add(new(i * size, i == count - 1 ? total - 1 : (i + 1) * size - 1));
    }

    public IReadOnlyList<Piece> All { get { lock (_lock) return [.. _all]; } }

    public (long From, long To) Rest(Piece piece) { lock (_lock) return (piece.Position, piece.End); }

    /// <summary>收到 <paramref name="count"/> 字节，写到哪里、写多少；后一半被分走以后，多收的不写。</summary>
    public (long At, int Count) Take(Piece piece, int count)
    {
        lock (_lock)
        {
            var (at, share) = (piece.Position, (int)Math.Min(count, piece.Left));
            piece.Position += share;
            return (at, share);
        }
    }

    public Piece? Split()
    {
        lock (_lock)
        {
            var slowest = _all.MaxBy(p => p.Left)!;
            if (slowest.Left < SmallestShare) return null;
            var end = slowest.End;
            slowest.End = slowest.Position + (slowest.Left + 1) / 2 - 1;
            _all.Add(new(slowest.End + 1, end));
            return _all[^1];
        }
    }
}

/// <summary>速度稳住以后加连接；加了不见快就不再加。照 Ghost Downloader 3 的智能加速。</summary>
public sealed class Acceleration
{
    public const int Step = 4;

    private readonly Queue<long> _speeds = [];
    private (double Time, int Connections, double Speed)? _tried;

    public bool Stopped { get; private set; }

    /// <summary>每秒问一次，返回要加几条连接。</summary>
    public int Sample(long speed, int connections, double now)
    {
        if (Stopped) return 0;
        _speeds.Enqueue(speed);
        if (_speeds.Count > 5) _speeds.Dequeue();
        var average = _speeds.Average();
        if (_speeds.Count < 5 || average == 0 || _speeds.Any(s => Math.Abs(s - average) / average > 0.15)) return 0;
        if (_tried is not { } before)
        {
            _tried = (now, connections, average);
            return Step;
        }
        if (now - before.Time <= 5) return 0;
        Stopped = average / before.Speed - 1 < 0.8 * ((double)connections / before.Connections - 1);
        _tried = null;
        return Stopped ? 0 : Step;
    }
}
