using Windows.Win32;
using Windows.Win32.Foundation;

namespace DJCat.Platform;

/// <summary>同一个用户同时只运行一个电教猫 Pro 6；再次打开只唤起正在运行的那个。</summary>
public sealed partial class SingleInstance : IDisposable
{
    private const string Name = @"Local\DJCatPro6";
    private const uint AnyProcess = uint.MaxValue; // ASFW_ANY

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _show;
    private RegisteredWaitHandle? _wait;

    private SingleInstance(Mutex mutex) => (_mutex, _show) = (mutex, new EventWaitHandle(false, EventResetMode.AutoReset, Name + ".Show"));

    /// <summary>已经有一个在运行时唤起它并返回 null。</summary>
    public static SingleInstance? TryStart()
    {
        var mutex = new Mutex(true, Name, out var first);
        if (first) return new(mutex);
        mutex.Dispose();
        // 这个进程是用户刚打开的，有权把窗口带到前台；把这份权利让给正在运行的那个。
        PInvoke.AllowSetForegroundWindow(AnyProcess);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, Name + ".Show");
        show.Set();
        return null;
    }

    /// <summary>又有人打开电教猫时调用 <paramref name="show"/>，在后台线程上。</summary>
    public void WhenOpenedAgain(Action show) => _wait = ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => show(), null, Timeout.Infinite, false);

    /// <summary>电教猫 Pro 5 正开着。两边用同一份设置文件，它存盘时会丢掉 Pro 6 改的，所以不能同时开。</summary>
    public static bool IsPro5Running => PInvoke.FindWindow("DJCatPro5IPC", null) != HWND.Null;

    public void Dispose()
    {
        _wait?.Unregister(null);
        _show.Dispose();
        _mutex.Dispose();
    }
}
