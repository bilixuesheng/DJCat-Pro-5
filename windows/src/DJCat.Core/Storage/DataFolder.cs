namespace DJCat.Core.Storage;

/// <summary>
/// App Data Directory 和里面的各个位置，照 Pro 5 的 <c>app/config/paths.py</c>：程序旁边有 <c>DJCatPro</c> 就是 Portable Mode，
/// 否则用户目录里有就用它，都没有时先试着建在程序旁边。
/// </summary>
public sealed record DataFolder(string App, string Root, bool IsPortable)
{
    private const string Name = "DJCatPro";

    public string Settings => Path.Combine(Root, "UserConfig.json");
    public string Logs => Path.Combine(Root, "Log");
    public string Programs => Path.Combine(Root, "Program");
    public string AppStoreCache => Path.Combine(Root, "AppStoreCache");
    public string AppStoreDownloads => Path.Combine(AppStoreCache, "downloads");
    public string HomeCardIcons => Path.Combine(Root, "HomeCardIcons");
    /// <summary>文件夹名就是正文里 Pasted Image 短名字的前缀，改名会让已有的投送找不到图。</summary>
    public string PastedImages => Path.Combine(Root, "粘贴图片");

    /// <param name="app">程序所在的文件夹（APP_DIR）。</param>
    /// <param name="localAppData">当前用户的 <c>%LOCALAPPDATA%</c>。</param>
    public static DataFolder Locate(string app, string localAppData)
    {
        string portable = Path.Combine(app, Name), user = Path.Combine(localAppData, Name);
        if (Directory.Exists(portable)) return new(app, portable, true);
        if (Directory.Exists(user)) return new(app, user, false);
        try
        {
            Directory.CreateDirectory(portable);
            return new(app, portable, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Directory.CreateDirectory(user);
            return new(app, user, false);
        }
    }
}
