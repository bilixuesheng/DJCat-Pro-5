using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;

namespace DJCat.Probe;

/// <summary>连续截屏。截图尽量快，帧数跟机器走；分析和存图在录完之后。</summary>
internal sealed class Recording
{
    public readonly record struct Frame(double Time, Shot Shot);

    public List<Frame> Frames { get; } = [];

    /// <summary>开始录，做 <paramref name="act"/>，再录这么久。时间从做完动作算起。</summary>
    /// <param name="look">怎么截一帧，平时是整屏。</param>
    public static Recording Of(Action act, int milliseconds, Func<Shot>? look = null)
    {
        look ??= Screen.Capture;
        var recording = new Recording();
        var clock = Stopwatch.StartNew();
        var acted = double.MaxValue;
        var camera = new Thread(() =>
        {
            var last = 0.0;
            while (clock.Elapsed.TotalMilliseconds < Volatile.Read(ref acted) + milliseconds)
            {
                var shot = look();
                var now = clock.Elapsed.TotalMilliseconds;
                recording.Frames.Add(new(now, shot));
                // 一帧 8 MB，至多每秒 100 帧。
                if (clock.Elapsed.TotalMilliseconds - last is < 10 and var spent) Thread.Sleep((int)(10 - spent));
                last = clock.Elapsed.TotalMilliseconds;
            }
        }) { Priority = ThreadPriority.AboveNormal };
        camera.Start();
        Thread.Sleep(60);
        try { act(); }
        catch
        {
            Volatile.Write(ref acted, double.MinValue); // 不停下来会一直录到内存用完
            throw;
        }
        Volatile.Write(ref acted, clock.Elapsed.TotalMilliseconds);
        camera.Join();
        var frames = recording.Frames.Select(f => f with { Time = f.Time - acted }).ToList();
        recording.Frames.Clear();
        recording.Frames.AddRange(frames);
        return recording;
    }

    /// <summary>所有不同的帧缩小了拼成一张图，标上时间。</summary>
    public void SaveSheet(string path, int width = 360)
    {
        var distinct = Frames.Where((f, i) => i == 0 || !f.Shot.Pixels.AsSpan().SequenceEqual(Frames[i - 1].Shot.Pixels)).Take(48).ToList();
        const int columns = 6;
        var height = width * distinct[0].Shot.Height / distinct[0].Shot.Width;
        var visual = new DrawingVisual();
        using (var draw = visual.RenderOpen())
            for (var i = 0; i < distinct.Count; i++)
            {
                var (time, shot) = distinct[i];
                var at = new Rect(i % columns * width, i / columns * height, width - 4, height - 4);
                draw.DrawImage(BitmapSource.Create(shot.Width, shot.Height, 96, 96, PixelFormats.Bgr32, null, shot.Pixels, shot.Width * 4), at);
                draw.DrawText(new FormattedText($"{time:F0} ms", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 16, Brushes.Yellow, 1), at.TopLeft);
            }
        var sheet = new RenderTargetBitmap(columns * width, ((distinct.Count - 1) / columns + 1) * height, 96, 96, PixelFormats.Pbgra32);
        sheet.Render(visual);
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(sheet) } };
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
