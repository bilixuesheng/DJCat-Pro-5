using DJCat.Core.Schedule;
using DJCat.Core.Speech;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.SpeechSynthesis;
using Windows.Storage.Streams;

namespace DJCat.Platform;

/// <summary>把一条播报放出来：内置铃声、本地音频、Windows 自带的语音或 Edge TTS。</summary>
/// <param name="bells">内置铃声所在的文件夹。</param>
public sealed class Speaker(string bells, EdgeSpeech edge)
{
    /// <summary>放完才结束。放不了就抛异常，说明可以直接给人看；连不上在线语音是 <see cref="HttpRequestException"/>。</summary>
    public async Task Play(BroadcastTask task, CancellationToken cancel)
    {
        if (task.Source is BroadcastSource.SystemSpeech or BroadcastSource.EdgeSpeech && string.IsNullOrWhiteSpace(task.Text)) throw new InvalidOperationException("还没有填要朗读的内容。");
        using var source = task.Source switch
        {
            BroadcastSource.Noon => Open(Path.Combine(bells, "1230.mp3")),
            BroadcastSource.Evening => Open(Path.Combine(bells, "1825.mp3")),
            BroadcastSource.ClassBell => Open(Path.Combine(bells, "class.mp3")),
            BroadcastSource.SystemSpeech => await Speak(task.Text),
            BroadcastSource.EdgeSpeech => MediaSource.CreateFromStream(await Hold(await edge.Synthesize(task.Text, task.Voice, cancel)), EdgeSpeech.AudioType),
            _ => Open(task.File),
        };
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var player = new MediaPlayer { AutoPlay = false, Volume = task.Volume / 100.0 };
        player.CommandManager.IsEnabled = false; // 不出现在系统的“正在播放”里，键盘上的播放键也管不到它
        var left = task.Repeat;
        player.MediaEnded += (ended, _) => // 回调里不碰 player：拿着它就成了放不掉的一圈
        {
            if (--left == 0)
            {
                done.TrySetResult();
                return;
            }
            ended.PlaybackSession.Position = TimeSpan.Zero;
            ended.Play();
        };
        player.MediaFailed += (_, e) =>
        {
            var code = (uint)(e.ExtendedErrorCode?.HResult ?? 0);
            done.TrySetException(new InvalidOperationException(code is >= 0xC00D36FA and <= 0xC00D36FD || e.Error is not (MediaPlayerError.SourceNotSupported or MediaPlayerError.DecodingError)
                ? $"系统放不出声音，请检查音箱或耳机（0x{code:X8}）。" // 那几个是没有声音设备、设备被占用或拔掉了、声音服务没开
                : $"这个文件放不了，请换成 mp3 或 wav（0x{code:X8}）。"));
        };
        using var stopped = cancel.Register(() => done.TrySetCanceled(cancel));
        player.Source = source;
        player.Play();
        await done.Task;
    }

    private static MediaSource Open(string path) =>
        File.Exists(path) ? MediaSource.CreateFromUri(new Uri(Path.GetFullPath(path))) : throw new InvalidOperationException(path.Length > 0 ? $"找不到音频文件「{path}」。" : "还没有选音频文件。");

    /// <summary>系统的默认语音说中文就用它，不然找一个说中文的。</summary>
    private static async Task<MediaSource> Speak(string text)
    {
        using var synthesizer = new SpeechSynthesizer();
        if (!IsChinese(synthesizer.Voice))
        {
            if (SpeechSynthesizer.AllVoices.FirstOrDefault(IsChinese) is { } chinese) synthesizer.Voice = chinese;
            else if (text.Any(c => c is >= '\u4E00' and <= '\u9FFF')) throw new InvalidOperationException("这台电脑没有装中文语音，可以改用 Edge TTS，或在 Windows 设置的“语音”里添加。");
        }
        var stream = await synthesizer.SynthesizeTextToStreamAsync(text);
        return MediaSource.CreateFromStream(stream, stream.ContentType);

        static bool IsChinese(VoiceInformation voice) => voice.Language.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<IRandomAccessStream> Hold(byte[] sound)
    {
        var stream = new InMemoryRandomAccessStream();
        using var writer = new DataWriter(stream);
        writer.WriteBytes(sound);
        await writer.StoreAsync();
        writer.DetachStream();
        stream.Seek(0);
        return stream;
    }
}
