using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.System.WinRT;

namespace DJCat.Platform;

/// <summary>系统的 <c>Windows.System.DispatcherQueue</c>，WinUI 自己那个不算；用系统合成器的线程必须有。</summary>
public static class SystemDispatcherQueue
{
    private static global::Windows.System.DispatcherQueueController? s_controller;

    public static void Ensure()
    {
        if (s_controller is not null || global::Windows.System.DispatcherQueue.GetForCurrentThread() is not null) return;
        PInvoke.CreateDispatcherQueueController(new DispatcherQueueOptions
        {
            dwSize = (uint)Marshal.SizeOf<DispatcherQueueOptions>(),
            threadType = DISPATCHERQUEUE_THREAD_TYPE.DQTYPE_THREAD_CURRENT,
            apartmentType = DISPATCHERQUEUE_THREAD_APARTMENTTYPE.DQTAT_COM_NONE,
        }, out s_controller).ThrowOnFailure();
    }
}
