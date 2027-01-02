using System.ComponentModel;
using System.Globalization;
using DJCat.Core.AppStore;
using DJCat.Core.Diagnostics;
using DJCat.Core.Settings;
using DJCat.Core.Time;

namespace DJCat.Core.Compatibility;

/// <summary>
/// 反弹窗拦截：有些软件按产品名把电教猫的窗口当广告关掉，所以给程序文件换一个普通的英文产品名（理由见 docs/adr/0014）。
/// 开着的程序改不了自己的文件，换名都是交给更新器：它等电教猫退出，改好了再打开。没能交给它时设置改回原样，返回原因。
/// </summary>
/// <param name="program">电教猫的程序文件；更新器在它旁边。</param>
/// <param name="honestName">没有伪装时的产品名。</param>
/// <param name="nameOnDisk">程序文件现在的产品名，读不到是 null。</param>
public sealed class AntiPopupBlock(CompatibilitySettings settings, SettingsFile file, Clock clock, IAppHost host, string program, string honestName, Func<string?> nameOnDisk)
{
    public const string Title = "反弹窗拦截";

    private readonly string _updater = Path.Combine(Path.GetDirectoryName(program)!, "updater.exe");
    private bool _tipHidden;
    private bool? _isNameLost;

    public CompatibilitySettings Settings => settings;
    public string HonestName => honestName;

    /// <summary>现在的伪装名，关着时也留着。</summary>
    public string Name => settings.DisguisedProductName.Value.Trim() is { Length: > 0 } name ? name : settings.DisguisedProductName.Default;

    /// <summary>开着时用的伪装名，关着是 null。</summary>
    public string? Disguise => settings.AntiPopupBlock.Value ? Name : null;

    /// <summary>程序文件该叫的名字。</summary>
    private string Wanted => Disguise ?? honestName;

    /// <summary>启动时该换名却没换成的原因；没有是空的。</summary>
    public string Problem { get; private set; } = "";

    /// <summary>更新器在等着，该马上退出了。</summary>
    public event Action? Handed;

    /// <summary>程序文件上的名字不是该有的那个，多半是更新或重装换掉了文件，要说一声；读不到名字时不算。只在第一次问时看文件。</summary>
    public bool IsNameLost => _isNameLost ??= nameOnDisk() is { } name && name != Wanted;

    /// <summary>知道名字丢了，这次不用再说。</summary>
    public void DismissLostName() => _isNameLost = false;

    /// <summary>另外想一个随机的名字，还没换。</summary>
    public string Suggest() => DisguisedName.Random(except: Name);

    /// <summary>自己填的名字能不能用；能用就去掉两头的空白，不能是 null。</summary>
    public string? Accept(string text) => text.Trim() is { Length: > 0 } name && name != honestName ? name : null;

    /// <summary>
    /// 自动管理到了日子就换一个名字重启。要在启动的第一步做，那时别的都还没开始：自动任务等重启回来才跑，不会跑两遍。
    /// </summary>
    /// <param name="silent">重启回来也静默。</param>
    /// <returns>更新器已经在等着，该马上退出了。</returns>
    public bool Rotate(bool silent)
    {
        if (!settings.AntiPopupBlock.Value || settings.AntiPopupBlockMode.Value != DisguiseMode.Auto) return false;
        var (today, last) = (Today, LastRotation);
        if (last is { } day && day <= today && today.DayNumber - day.DayNumber < settings.AntiPopupBlockRotateDays.Value) return false;
        // 先记下今天换过再重启：名字没改成时，下次启动不会又因为同一次到点重启，一直转圈。
        Remember(today);
        if (last is null) return false; // 刚开始算，到日子再换
        Problem = Change(on: true, Suggest(), silent: silent) ?? "";
        return Problem.Length == 0;
    }

    /// <summary>
    /// 重装之类的换掉了程序文件，伪装名没了：自己写回去再重启，不用人点。和 <see cref="Rotate"/> 一样要在启动的第一步做。
    /// 上次交给更新器改名就没改成的（UAC 点了「否」、文件写不进去）不再试，不然每次启动都要重启一遍；那时请人点「立即恢复」。
    /// </summary>
    /// <param name="silent">重启回来也静默。</param>
    /// <returns>更新器已经在等着，该马上退出了。</returns>
    public bool Recover(bool silent)
    {
        if (!IsNameLost)
        {
            settings.AntiPopupBlockRenaming.Value = false;
            return false;
        }
        return settings.AntiPopupBlock.Value && !settings.AntiPopupBlockRenaming.Value && Change(on: true, Name, silent: silent) is null;
    }

    /// <summary>开或者关。自动管理时一开就换个随机的名字，不用所有电脑都一样的那个。</summary>
    public string? Turn(bool on) => Change(on, on && settings.AntiPopupBlockMode.Value == DisguiseMode.Auto ? Suggest() : Name, renamed: on);

    public string? Rename(string name) => Change(on: true, name, renamed: true);

    /// <summary>把该有的名字再写一遍。</summary>
    public string? Restore() => Change(settings.AntiPopupBlock.Value, Name);

    /// <param name="renamed">下次自动换名从今天起算。</param>
    private string? Change(bool on, string name, bool renamed = false, bool silent = false)
    {
        var (wasOn, old, last) = (settings.AntiPopupBlock.Value, settings.DisguisedProductName.Value, settings.AntiPopupBlockRotatedOn.Value);
        var renaming = settings.AntiPopupBlockRenaming.Value;
        (settings.AntiPopupBlock.Value, settings.DisguisedProductName.Value, settings.AntiPopupBlockRenaming.Value) = (on, name, true);
        if (renamed) Remember(Today);
        if (HandOver(silent) is { } problem)
        {
            (settings.AntiPopupBlock.Value, settings.DisguisedProductName.Value, settings.AntiPopupBlockRotatedOn.Value, settings.AntiPopupBlockRenaming.Value) = (wasOn, old, last, renaming);
            return problem;
        }
        Handed?.Invoke();
        return null;
    }

    private string? HandOver(bool silent)
    {
        const string failed = "无法启动助手改名，请稍后再试。";
        if (!File.Exists(_updater)) return "找不到 updater.exe，无法改名生效。";
        try
        {
            file.Flush(); // 没存下来就不能重启：下次启动还是老样子，又会再来一遍
            Log.Info($"产品名要换成“{Wanted}”，重启电教猫");
            return host.Start(_updater, ["--stamp-product-name", Environment.ProcessId.ToString(), program, Wanted, silent ? "1" : "0"], Path.GetTempPath()) is null ? failed : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
        {
            Log.Error("没能换产品名", e);
            return e is Win32Exception ? failed : $"设置没能存盘：{e.Reason()}";
        }
    }

    private DateOnly Today => DateOnly.FromDateTime(clock.Now);

    private void Remember(DateOnly day) => settings.AntiPopupBlockRotatedOn.Value = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>上次换名是哪天；没换过或者读不懂是 null。只看日期，后面带着时间也认。</summary>
    private DateOnly? LastRotation => settings.AntiPopupBlockRotatedOn.Value.Trim() is var text && DateOnly.TryParseExact(text[..Math.Min(10, text.Length)], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    /// <summary>反拦截提示该不该显示：开着、不要了或者这次关掉过就不显示。</summary>
    public bool ShowsTip => !settings.AntiPopupBlock.Value && !settings.AntiPopupBlockTipDismissed.Value && !_tipHidden;

    /// <summary>这次先藏起来，下次启动再说。</summary>
    public void HideTip() => _tipHidden = true;

    public void DismissTip() => settings.AntiPopupBlockTipDismissed.Value = true;
}
