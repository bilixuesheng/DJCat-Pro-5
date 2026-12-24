namespace DJCat.Core.AppStore;

public enum NoticeLevel { Info, Success, Warning, Error }

/// <summary>规则要对人说的话，由界面显示。</summary>
public interface IMessages
{
    /// <summary>右下角的一条提示，几秒后自己收起。</summary>
    void Show(NoticeLevel level, string title, string text, int seconds);

    /// <summary>问一句，点了 <paramref name="yes"/> 才算答应。</summary>
    Task<bool> Ask(string title, string text, string yes);
}
