using Microsoft.Win32;

namespace DJCat.Platform;

/// <summary>开机启动：当前用户的 Run 注册表项。名字与 Pro 5 相同，换版本以后仍是那一条，不会一开机起来两个。</summary>
public static class RunAtLogin
{
    public static void Set(bool on)
    {
        using var run = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        if (on) run.SetValue("DJCatPro5", $"\"{Environment.ProcessPath}\" --silence");
        else run.DeleteValue("DJCatPro5", throwOnMissingValue: false);
    }
}
