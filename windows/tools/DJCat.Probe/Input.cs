using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace DJCat.Probe;

/// <summary>真实的键盘和鼠标输入。</summary>
internal static class Input
{
    /// <param name="held">按着哪个键（Ctrl、Shift）再按它。</param>
    public static void Key(VIRTUAL_KEY key, VIRTUAL_KEY held = default)
    {
        if (held != default) Send(held, 0);
        Send(key, 0);
        Send(key, KEYBD_EVENT_FLAGS.KEYEVENTF_KEYUP);
        if (held != default) Send(held, KEYBD_EVENT_FLAGS.KEYEVENTF_KEYUP);
        Thread.Sleep(30);
    }

    private static void Send(VIRTUAL_KEY key, KEYBD_EVENT_FLAGS flags)
    {
        // 小键盘以外的 Insert、Home、End 要标成扩展键，不然按着 Shift 时会被当成小键盘上的数字。
        if (key is VIRTUAL_KEY.VK_INSERT or VIRTUAL_KEY.VK_HOME or VIRTUAL_KEY.VK_END) flags |= KEYBD_EVENT_FLAGS.KEYEVENTF_EXTENDEDKEY;
        Send(new INPUT { type = INPUT_TYPE.INPUT_KEYBOARD, Anonymous = { ki = new() { wVk = key, dwFlags = flags } } });
        Thread.Sleep(30);
    }

    /// <summary>像真鼠标那样送移动，不用 SetCursorPos：那样按住时界面收不到移动。</summary>
    public static void Move(int x, int y) => Mouse(MOUSE_EVENT_FLAGS.MOUSEEVENTF_MOVE | MOUSE_EVENT_FLAGS.MOUSEEVENTF_ABSOLUTE, Unit(x, Screen.Width), Unit(y, Screen.Height));

    // 65536 份分满一屏，取像素正中，免得舍入到旁边那个。
    private static int Unit(int at, int size) => (int)(((long)at * 65536 + 32768) / size);

    public static void Down() => Mouse(MOUSE_EVENT_FLAGS.MOUSEEVENTF_LEFTDOWN);
    public static void Up() => Mouse(MOUSE_EVENT_FLAGS.MOUSEEVENTF_LEFTUP);

    /// <summary>鼠标微动一下：有的界面只认收到过的移动。</summary>
    public static void Nudge() => Mouse(MOUSE_EVENT_FLAGS.MOUSEEVENTF_MOVE, 1, 0);

    public static void Click(int x, int y)
    {
        Move(x, y);
        Nudge();
        Thread.Sleep(60);
        Down();
        Thread.Sleep(60);
        Up();
    }

    /// <summary>在这一点上转滚轮，正数往上。</summary>
    public static void Wheel(int x, int y, int notches)
    {
        Move(x, y);
        Nudge();
        Thread.Sleep(30);
        for (var i = 0; i < Math.Abs(notches); i++) Mouse(MOUSE_EVENT_FLAGS.MOUSEEVENTF_WHEEL, data: Math.Sign(notches) * 120);
    }

    private static void Mouse(MOUSE_EVENT_FLAGS flags, int dx = 0, int dy = 0, int data = 0) =>
        Send(new INPUT { type = INPUT_TYPE.INPUT_MOUSE, Anonymous = { mi = new() { dwFlags = flags, dx = dx, dy = dy, mouseData = (uint)data } } });

    private static void Send(INPUT input)
    {
        if (PInvoke.SendInput([input], Marshal.SizeOf<INPUT>()) != 1) throw new ProbeFailed("系统没有接受输入");
    }
}
