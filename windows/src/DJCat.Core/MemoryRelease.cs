namespace DJCat.Core;

/// <summary>
/// 主窗口藏在托盘里时什么时候交还内存：藏满十分钟关掉它（下次打开重建）并修剪内存；静默启动后一分钟也修剪一次。
/// 只管时机，关窗口、修剪和计时由外面给。
/// </summary>
/// <param name="release">关掉主窗口；里面有不能丢的东西时不关，返回 false。本来就没有主窗口也算关掉了。</param>
/// <param name="isShowing">有展示窗口开着；这时修剪只会让它卡一下。</param>
/// <param name="trim">修剪内存。</param>
/// <param name="schedule">过这么久叫一次 <see cref="Tick"/>，之前定的作废；null 是不用叫了。</param>
public sealed class MemoryRelease(Func<bool> release, Func<bool> isShowing, Action trim, Action<TimeSpan?> schedule)
{
    public static readonly TimeSpan AfterHidden = TimeSpan.FromMinutes(10), AfterSilentStart = TimeSpan.FromMinutes(1), Retry = TimeSpan.FromMinutes(1);

    private bool _trimmed;

    public void StartedSilently() => schedule(AfterSilentStart);

    /// <summary>主窗口藏进托盘，或者又打开了；最小化不算藏，Windows 那时自己会修剪。</summary>
    public void WindowChanged(bool isVisible)
    {
        _trimmed = false;
        schedule(isVisible ? null : AfterHidden);
    }

    public void Tick()
    {
        var released = release();
        var showing = isShowing();
        // 主窗口里留着没投送的正文时可能一直关不掉，先修剪一次；关掉以后再修剪一次。
        if (!showing && (released || !_trimmed))
        {
            _trimmed = true;
            trim();
        }
        schedule(released && !showing ? null : Retry);
    }
}
