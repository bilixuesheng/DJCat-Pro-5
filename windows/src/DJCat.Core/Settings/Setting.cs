using System.Text.Json.Nodes;

namespace DJCat.Core.Settings;

/// <summary>设置文件里的一项，不管它是什么类型。</summary>
public abstract class Setting(string group, string name)
{
    public string Group { get; } = group;
    public string Name { get; } = name;

    /// <summary>值写进文件的样子。</summary>
    public abstract JsonNode? Stored { get; }
    public abstract JsonNode? StoredDefault { get; }

    /// <summary>值换成 <paramref name="change"/> 改过的样子，没变就不动。</summary>
    internal abstract void Rewrite(Func<JsonNode?, JsonNode?> change);
}

/// <summary>设置文件里的一项。值读不懂时按默认值，文件里的原文留到下一次改这一项为止。</summary>
public sealed class Setting<T> : Setting
{
    private readonly SettingsFile _file;
    private readonly Func<JsonNode, (bool, T)> _read;
    private readonly Func<T, JsonNode?> _write;
    private readonly Func<T, T> _correct;
    private T _value;

    internal Setting(SettingsFile file, string group, string name, T fallback, Func<JsonNode, (bool, T)> read, Func<T, JsonNode?> write, Func<T, T>? correct = null) : base(group, name)
    {
        (_file, Default, _read, _write, _correct) = (file, fallback, read, write, correct ?? (x => x));
        _value = fallback;
        if (file.Read(group, name) is { } node)
        {
            try
            {
                if (read(node) is (true, var value)) (_value, IsStored) = (_correct(value), true);
            }
            catch (Exception e) when (e is InvalidOperationException or FormatException or OverflowException) { }
        }
        file.Register(this);
    }

    public T Default { get; }
    public override JsonNode? Stored => _write(_value);
    public override JsonNode? StoredDefault => _write(Default);

    /// <summary>文件里有这一项并且读懂了；假的时候 <see cref="Value"/> 是默认值。</summary>
    public bool IsStored { get; private set; }

    /// <summary>改了才存盘并通知；在改它的那个线程上通知。</summary>
    public T Value
    {
        get => _value;
        set
        {
            value = _correct(value);
            if (EqualityComparer<T>.Default.Equals(_value, value)) return;
            (_value, IsStored) = (value, true);
            _file.Write(Group, Name, _write(value));
            Changed?.Invoke(value);
        }
    }

    public event Action<T>? Changed;

    /// <summary>现在就按这个值办一次，以后每次改了再办。</summary>
    public void Follow(Action<T> apply)
    {
        apply(_value);
        Changed += apply;
    }

    public void Reset() => Value = Default;

    internal override void Rewrite(Func<JsonNode?, JsonNode?> change)
    {
        if (change(Stored) is { } node && !JsonNode.DeepEquals(node, Stored) && _read(node) is (true, var value)) Value = value;
    }
}
