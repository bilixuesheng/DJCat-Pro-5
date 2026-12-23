using DJCat.Core.Settings;

namespace DJCat.Core.AppStore;

/// <summary>安装位置正在做什么。只有搬动文件的时候不能安装、更新、卸载或打开任何应用。</summary>
public enum LocationState { Idle, Checking, Relocating, Cleaning }

/// <summary>
/// Application Install Location：全部 Installed Application 所在的文件夹。设置里空着是默认位置，随 App Data Directory 走；
/// 自定义位置存绝对路径。
/// </summary>
public sealed class InstallLocation(AppStoreSettings settings, string standard)
{
    public string Standard { get; } = standard;
    public bool IsStandard => string.IsNullOrWhiteSpace(settings.InstallLocation.Value);
    public string Folder => IsStandard ? Standard : settings.InstallLocation.Value;

    /// <summary>自定义位置不在（U 盘拔了）就是不可用，不重建：重建的话新装的应用和原来的分在两处。</summary>
    public bool IsAvailable => IsStandard || Directory.Exists(Folder);

    public LocationState State
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            StateChanged?.Invoke();
        }
    }

    public event Action? StateChanged;
}
