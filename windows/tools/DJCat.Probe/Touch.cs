using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.UI.Controls;
using Windows.Win32.UI.Input.Pointer;
using Windows.Win32.UI.WindowsAndMessaging;

namespace DJCat.Probe;

/// <summary>注入一根手指。</summary>
internal static class Touch
{
    private static readonly Lock s_lock = new();
    private static (int X, int Y)? s_at;
    private static bool s_ready;

    public static void Down(int x, int y)
    {
        lock (s_lock)
        {
            Send(x, y, POINTER_FLAGS.POINTER_FLAG_DOWN | POINTER_FLAGS.POINTER_FLAG_INRANGE | POINTER_FLAGS.POINTER_FLAG_INCONTACT);
            s_at = (x, y);
        }
        // 按住不动也得一直报位置，不然系统过一会儿就当手指已经不在了。
        new Thread(() =>
        {
            while (true)
            {
                Thread.Sleep(20);
                lock (s_lock)
                {
                    if (s_at is not { } at) return;
                    try { Send(at.X, at.Y, POINTER_FLAGS.POINTER_FLAG_UPDATE | POINTER_FLAGS.POINTER_FLAG_INRANGE | POINTER_FLAGS.POINTER_FLAG_INCONTACT); }
                    catch (ProbeFailed) { return; } // 松开时会再报一次
                }
            }
        }) { IsBackground = true }.Start();
    }

    public static void Move(int x, int y)
    {
        lock (s_lock)
        {
            s_at = (x, y);
            Send(x, y, POINTER_FLAGS.POINTER_FLAG_UPDATE | POINTER_FLAGS.POINTER_FLAG_INRANGE | POINTER_FLAGS.POINTER_FLAG_INCONTACT);
        }
    }

    /// <summary>在最后的位置松开；系统不接受松开时换位置。</summary>
    public static void Up()
    {
        lock (s_lock)
        {
            var (x, y) = s_at!.Value;
            s_at = null;
            Send(x, y, POINTER_FLAGS.POINTER_FLAG_UP);
        }
    }

    public static void Tap(int x, int y)
    {
        // 机器一卡，位置报晚了，系统就当手指已经不在，松开时报错，这一下也没点着：再点一次。
        try { Once(); }
        catch (ProbeFailed)
        {
            Thread.Sleep(300);
            Once();
        }

        void Once()
        {
            Down(x, y);
            Thread.Sleep(60);
            Up();
        }
    }

    public static void Drag(int x, int y, int toX, int toY, int milliseconds = 300)
    {
        Down(x, y);
        var steps = milliseconds / 10;
        for (var i = 1; i <= steps; i++)
        {
            Thread.Sleep(10);
            Move(x + (toX - x) * i / steps, y + (toY - y) * i / steps);
        }
        Thread.Sleep(150); // 停稳了再松手，不甩出去
        Up();
    }

    private static void Send(int x, int y, POINTER_FLAGS flags)
    {
        if (!s_ready && !PInvoke.InitializeTouchInjection(1, TOUCH_FEEDBACK_MODE.TOUCH_FEEDBACK_NONE)) throw new ProbeFailed($"这台机器不让注入触控：{Marshal.GetLastPInvokeErrorMessage()}");
        s_ready = true;
        var contact = new POINTER_TOUCH_INFO
        {
            pointerInfo = new() { pointerType = POINTER_INPUT_TYPE.PT_TOUCH, pointerFlags = flags, ptPixelLocation = new(x, y) },
            rcContact = new() { left = x - 2, top = y - 2, right = x + 2, bottom = y + 2 },
            touchMask = PInvoke.TOUCH_MASK_CONTACTAREA,
        };
        if (!PInvoke.InjectTouchInput([contact])) throw new ProbeFailed($"系统没有接受触控 {flags} ({x}, {y})：{Marshal.GetLastPInvokeErrorMessage()}");
    }
}
