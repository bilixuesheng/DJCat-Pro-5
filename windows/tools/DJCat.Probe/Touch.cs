using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Controls;
using Windows.Win32.UI.Input.Pointer;
using Windows.Win32.UI.WindowsAndMessaging;

namespace DJCat.Probe;

/// <summary>一根真实的手指（系统的触控注入）。</summary>
internal static class Touch
{
    private static bool s_ready;

    public static void Down(int x, int y) => Send(x, y, POINTER_FLAGS.POINTER_FLAG_DOWN | POINTER_FLAGS.POINTER_FLAG_INRANGE | POINTER_FLAGS.POINTER_FLAG_INCONTACT);
    public static void Move(int x, int y) => Send(x, y, POINTER_FLAGS.POINTER_FLAG_UPDATE | POINTER_FLAGS.POINTER_FLAG_INRANGE | POINTER_FLAGS.POINTER_FLAG_INCONTACT);
    public static void Up(int x, int y) => Send(x, y, POINTER_FLAGS.POINTER_FLAG_UP);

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
        Move(toX, toY);
        Up(toX, toY);
    }

    private static void Send(int x, int y, POINTER_FLAGS flags)
    {
        if (!s_ready && !PInvoke.InitializeTouchInjection(1, TOUCH_FEEDBACK_MODE.TOUCH_FEEDBACK_NONE)) throw new ProbeFailed("这台机器不让注入触控");
        s_ready = true;
        var contact = new POINTER_TOUCH_INFO
        {
            pointerInfo = new() { pointerType = POINTER_INPUT_TYPE.PT_TOUCH, pointerFlags = flags, ptPixelLocation = new(x, y) },
            rcContact = new() { left = x - 2, top = y - 2, right = x + 2, bottom = y + 2 },
            touchMask = PInvoke.TOUCH_MASK_CONTACTAREA,
        };
        if (!PInvoke.InjectTouchInput([contact])) throw new ProbeFailed("系统没有接受触控");
    }
}
