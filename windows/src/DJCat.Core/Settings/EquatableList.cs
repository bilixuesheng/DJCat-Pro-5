using System.Collections;
using System.Text.Json.Nodes;

namespace DJCat.Core.Settings;

/// <summary>按内容比较的只读列表。</summary>
public sealed class EquatableList<T>(IEnumerable<T> items) : IReadOnlyList<T>, IEquatable<EquatableList<T>>
{
    private readonly T[] _items = [.. items];

    public T this[int index] => _items[index];
    public int Count => _items.Length;
    public bool Equals(EquatableList<T>? other) => other is not null && _items.AsSpan().SequenceEqual(other._items);
    public override bool Equals(object? obj) => Equals(obj as EquatableList<T>);
    public override int GetHashCode() => _items.Aggregate(_items.Length, HashCode.Combine);
    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();
}

/// <summary>一段 JSON，按文字比较；每次 <see cref="Node"/> 都给一份新的，改了不会影响存着的。</summary>
public readonly record struct Json(string Text)
{
    public JsonNode? Node() => JsonNode.Parse(Text);
}
