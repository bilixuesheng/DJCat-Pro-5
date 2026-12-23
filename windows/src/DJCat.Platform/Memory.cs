using System.Diagnostics;
using DJCat.Core.Diagnostics;
using Windows.Win32;

namespace DJCat.Platform;

/// <summary>这个进程占的内存，单位 MB。工作集是任务管理器里看到的，专用内存是真正申请着的。</summary>
public readonly record struct Memory(long WorkingSet, long Private)
{
    public static Memory Now
    {
        get
        {
            using var process = Process.GetCurrentProcess();
            return new(process.WorkingSet64 >> 20, process.PrivateMemorySize64 >> 20);
        }
    }

    /// <summary>
    /// 回收垃圾，再把用不到的页交还给 Windows，记下前后的数字。在后台线程里调：界面对象的终结器要回界面线程上放手，界面线程不能反过来等它们。
    /// </summary>
    /// <param name="before">开始释放之前的占用。</param>
    public static void Trim(Memory before)
    {
        for (var i = 0; i < 2; i++) // 第二遍收终结器刚放开的
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }
        using var process = Process.GetCurrentProcess();
        if (!PInvoke.EmptyWorkingSet(process.SafeHandle)) Log.Warn("修剪内存失败");
        var after = Now;
        Log.Info($"交还内存：工作集 {before.WorkingSet} → {after.WorkingSet} MB，专用 {before.Private} → {after.Private} MB");
    }
}
