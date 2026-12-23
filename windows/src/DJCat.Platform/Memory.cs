using System.Diagnostics;
using DJCat.Core.Diagnostics;
using Windows.Win32;
using Windows.Win32.System.Memory;

namespace DJCat.Platform;

/// <summary>这个进程占的内存，单位 MB。工作集是任务管理器里看到的，专用内存是真正申请着的。</summary>
public readonly record struct Memory(long WorkingSet, long Private)
{
    private static readonly List<(string Name, WeakReference Thing)> Gone = [];
    private static readonly Dictionary<string, int> Counts = [];

    public static Memory Now
    {
        get
        {
            using var process = Process.GetCurrentProcess();
            return new(process.WorkingSet64 >> 20, process.PrivateMemorySize64 >> 20);
        }
    }

    /// <summary>这扇窗口或这一页用完了。下次 <see cref="Trim"/> 以后它要是还在，就是有谁忘了放手，日志里会点名。</summary>
    public static void LetGo(object done)
    {
        lock (Gone)
        {
            var type = done.GetType().Name;
            Gone.Add(($"第 {Counts[type] = Counts.GetValueOrDefault(type) + 1} 个 {type}", new(done)));
        }
    }

    /// <summary>
    /// 回收用完的界面，不让界面停顿。它们占的大头（图片、画面）不在 .NET 的堆里，.NET 看不到，自己很久才想起来收一次。
    /// </summary>
    public static async void Collect()
    {
        for (var i = 0; i < 2; i++) // 第二遍收终结器刚放开的
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: false);
            await Task.Delay(1000).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 回收垃圾，再把用不到的内存交还给 Windows，记下前后的数字。在后台线程里调：界面对象的终结器要回界面线程上放手，界面线程不能反过来等它们。
    /// </summary>
    /// <param name="before">开始释放之前的占用。</param>
    public static unsafe void Trim(Memory before)
    {
        // WinUI 收到终结器的放手以后，要等界面线程有空才真放，之后它拿着的才能再收，所以隔一会儿再来一遍。
        for (var i = 0; i < 2 || i < (Environment.GetEnvironmentVariable("DJCAT_LEAK") == "rest" ? 40 : 8) && Left().Length > 0; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            Thread.Sleep(100);
        }
        // WinUI 释放的小块内存留在各个堆的缓存里，让 Windows 收回去。
        var version = (Version: 1u, Flags: 0u); // HEAP_OPTIMIZE_RESOURCES_INFORMATION
        if (!PInvoke.HeapSetInformation(default, HEAP_INFORMATION_CLASS.HeapOptimizeResources, &version, 8)) Log.Warn("整理堆失败");
        using var process = Process.GetCurrentProcess();
        if (!PInvoke.EmptyWorkingSet(process.SafeHandle)) Log.Warn("修剪内存失败");
        var after = Now;
        Log.Info($"交还内存：工作集 {before.WorkingSet} → {after.WorkingSet} MB，专用 {before.Private} → {after.Private} MB，其中 .NET 占 {GC.GetGCMemoryInfo().TotalCommittedBytes >> 20} MB{Left()}");
    }

    /// <summary>该没了却还在的那些。</summary>
    private static string Left()
    {
        lock (Gone)
        {
            Gone.RemoveAll(gone => !gone.Thing.IsAlive);
            return Gone.Count > 0 ? "，没放掉：" + string.Join("、", Gone.Select(gone => gone.Name)) : "";
        }
    }
}
