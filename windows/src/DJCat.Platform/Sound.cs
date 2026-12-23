using Windows.Win32;
using Windows.Win32.Media.Audio;

namespace DJCat.Platform;

/// <summary>放一段 .wav 提示音。同一时间只有一段，后来的顶掉前面的；没有声卡时什么都不发生。</summary>
public static class Sound
{
    public static void Play(string path) => PInvoke.PlaySound(path, null, SND_FLAGS.SND_FILENAME | SND_FLAGS.SND_ASYNC | SND_FLAGS.SND_NODEFAULT);

    public static void Stop() => PInvoke.PlaySound(null, null, 0);
}
