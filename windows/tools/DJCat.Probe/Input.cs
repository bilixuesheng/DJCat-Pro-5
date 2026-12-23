using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace DJCat.Probe;

/// <summary>真实的键盘和鼠标输入。</summary>
internal static class Input
{
    public static void Key(VIRTUAL_KEY key)
    {
        Send(new INPUT { type = INPUT_TYPE.INPUT_KEYBOARD, Anonymous = { ki = new() { wVk = key } } });
        Thread.Sleep(30);
        Send(new INPUT { type = INPUT_TYPE.INPUT_KEYBOARD, Anonymous = { ki = new() { wVk = key, dwFlags = KEYBD_EVENT_FLAGS.KEYEVENTF_KEYUP } } });
        Thread.Sleep(60);
    }

    public static void Move(int x, int y) => PInvoke.SetCursorPos(x, y);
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

    private static void Mouse(MOUSE_EVENT_FLAGS flags, int dx = 0, int dy = 0) =>
        Send(new INPUT { type = INPUT_TYPE.INPUT_MOUSE, Anonymous = { mi = new() { dwFlags = flags, dx = dx, dy = dy } } });

    private static void Send(INPUT input)
    {
        if (PInvoke.SendInput([input], Marshal.SizeOf<INPUT>()) != 1) throw new ProbeFailed("系统没有接受输入");
    }
}
