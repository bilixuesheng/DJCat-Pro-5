using DJCat.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace DJCat.App.Shell;

/// <summary>一块界面对设置的监听，界面没了时一起断开。</summary>
internal sealed partial class Bindings : IDisposable
{
    private readonly List<Action> _undo = [];

    /// <summary>这块界面又露面了：不跟着设置走的内容（走着的时间、缓存大小）在这时重新取。</summary>
    public event Action? Shown;

    public void NotifyShown() => Shown?.Invoke();

    /// <summary>界面没了时跟着做的事。</summary>
    public void OnDispose(Action undo) => _undo.Add(undo);

    public void Watch<T>(Setting<T> setting, Action<T> changed)
    {
        setting.Changed += changed;
        _undo.Add(() => setting.Changed -= changed);
    }

    public void Follow<T>(Setting<T> setting, Action<T> apply)
    {
        apply(setting.Value);
        Watch(setting, apply);
    }

    public void Dispose()
    {
        foreach (var undo in _undo) undo();
        _undo.Clear();
        Shown = null;
    }

    /// <summary>现在看不看得见：自己和外面各层都没藏，窗口也开着。</summary>
    public static bool IsVisible(FrameworkElement element)
    {
        if (!element.IsLoaded || element.XamlRoot is not { IsHostVisible: true }) return false;
        for (DependencyObject? e = element; e is not null; e = VisualTreeHelper.GetParent(e))
            if (e is UIElement { Visibility: Visibility.Collapsed }) return false;
        return true;
    }
}
