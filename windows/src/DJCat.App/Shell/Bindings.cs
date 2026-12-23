using DJCat.Core.Settings;

namespace DJCat.App.Shell;

/// <summary>一块界面对设置的监听，界面没了时一起断开。</summary>
internal sealed partial class Bindings : IDisposable
{
    private readonly List<Action> _undo = [];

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
    }
}
