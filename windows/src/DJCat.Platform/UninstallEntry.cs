using Microsoft.Win32;

namespace DJCat.Platform;

/// <summary>
/// Windows「设置 › 应用」里电教猫那一条。入口由安装包写下，更新是整个目录换掉，安装包放的卸载程序跟着没了，入口却还指着它；
/// 所以每次启动核对一次，没了就改指每个版本都带着的 <c>updater.exe --uninstall</c>。重新运行一次安装包又会换回去。
/// </summary>
public static class UninstallEntry
{
    private const string Entry = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{F8AFEC7D-367E-4C7E-8079-C7D721ACF4B3}_is1"; // Pro 5 起就是它
    private const string OldName = "电教猫 Pro 5";

    /// <summary>让入口说的就是 <paramref name="folder"/> 里的这一版。没有入口（免安装的压缩包）或者说的是别的目录，就什么都不做。</summary>
    public static void Repair(string folder, string name, string version)
    {
        using var entry = Registry.CurrentUser.OpenSubKey(Entry, writable: true);
        if (entry?.GetValue("InstallLocation") is not string location || !Same(location, folder)) return;
        Set("DisplayName", $"{name} {version}");
        Set("DisplayVersion", version);
        if (File.Exists(Path.Combine(folder, "unins000.exe"))) return;
        var command = $"\"{Path.Combine(folder, "updater.exe")}\" --uninstall";
        Set("UninstallString", command);
        Set("QuietUninstallString", $"{command} --quiet");
        // 从 Pro 5 更新上来的，快捷方式还叫老名字。
        foreach (var place in (Environment.SpecialFolder[])[Environment.SpecialFolder.Programs, Environment.SpecialFolder.DesktopDirectory])
        {
            string shortcuts = Environment.GetFolderPath(place), old = Path.Combine(shortcuts, $"{OldName}.lnk");
            if (File.Exists(old)) File.Move(old, Path.Combine(shortcuts, $"{name}.lnk"), overwrite: true);
        }

        void Set(string value, string text)
        {
            if (entry.GetValue(value) as string != text) entry.SetValue(value, text);
        }
    }

    private static bool Same(string a, string b) => string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);
}
