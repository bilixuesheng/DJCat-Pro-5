using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Controls;
using Windows.Win32.UI.WindowsAndMessaging;

namespace DJCat.Platform;

/// <summary>系统自带的进度窗口（TaskDialog）：界面已经关掉、还有事要等的时候用。</summary>
public static class ProgressDialog
{
    private const int Steps = 1000;

    /// <summary>等 <paramref name="work"/> 结束，不管成没成；一秒内做完的不出窗口，免得闪一下。</summary>
    /// <param name="look">做到哪里了：0 到 1，和要显示的话。</param>
    /// <param name="cancel">点了「取消」；<paramref name="work"/> 停下来窗口才关。</param>
    public static unsafe void Wait(Task work, string title, string heading, Func<(double Done, string Text)> look, Action cancel)
    {
        if (Task.WaitAny([work], 1000) == 0) return;
        var isCanceled = false;
        PFTASKDIALOGCALLBACK callback = (window, message, wParam, _, _) =>
        {
            switch (message)
            {
                case TASKDIALOG_NOTIFICATIONS.TDN_CREATED:
                    PInvoke.SendMessage(window, (uint)TASKDIALOG_MESSAGES.TDM_SET_PROGRESS_BAR_RANGE, 0, Steps << 16);
                    PInvoke.SetForegroundWindow(window);
                    break;
                case TASKDIALOG_NOTIFICATIONS.TDN_TIMER when work.IsCompleted:
                    PInvoke.SendMessage(window, (uint)TASKDIALOG_MESSAGES.TDM_CLICK_BUTTON, (nuint)MESSAGEBOX_RESULT.IDCANCEL, 0);
                    break;
                case TASKDIALOG_NOTIFICATIONS.TDN_TIMER when !isCanceled:
                    var (done, text) = look();
                    PInvoke.SendMessage(window, (uint)TASKDIALOG_MESSAGES.TDM_SET_PROGRESS_BAR_POS, (nuint)(Math.Clamp(done, 0, 1) * Steps), 0);
                    Say(window, text);
                    break;
                case TASKDIALOG_NOTIFICATIONS.TDN_BUTTON_CLICKED when !work.IsCompleted:
                    isCanceled = true;
                    PInvoke.SendMessage(window, (uint)TASKDIALOG_MESSAGES.TDM_ENABLE_BUTTON, (nuint)MESSAGEBOX_RESULT.IDCANCEL, 0);
                    Say(window, "正在取消…");
                    cancel();
                    return HRESULT.S_FALSE; // 还不关
            }
            return HRESULT.S_OK;
        };
        fixed (char* titleText = title, headingText = heading, text = look().Text, cancelText = "取消") // 自带的「取消」跟着 Windows 的语言，会是英文
        {
            var button = new TASKDIALOG_BUTTON { nButtonID = (int)MESSAGEBOX_RESULT.IDCANCEL, pszButtonText = cancelText };
            var config = new TASKDIALOGCONFIG
            {
                cbSize = (uint)Marshal.SizeOf<TASKDIALOGCONFIG>(),
                dwFlags = TASKDIALOG_FLAGS.TDF_SHOW_PROGRESS_BAR | TASKDIALOG_FLAGS.TDF_CALLBACK_TIMER | TASKDIALOG_FLAGS.TDF_CAN_BE_MINIMIZED,
                cButtons = 1, pButtons = &button,
                pszWindowTitle = titleText, pszMainInstruction = headingText, pszContent = text,
                pfCallback = callback,
            };
            PInvoke.TaskDialogIndirect(config);
        }
        GC.KeepAlive(callback);
        Task.WaitAny([work]); // 窗口没开起来也等到底
    }

    private static unsafe void Say(HWND window, string text)
    {
        fixed (char* words = text) PInvoke.SendMessage(window, (uint)TASKDIALOG_MESSAGES.TDM_UPDATE_ELEMENT_TEXT, (nuint)TASKDIALOG_ELEMENTS.TDE_CONTENT, (nint)words);
    }
}
