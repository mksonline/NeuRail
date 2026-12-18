using System.Collections;

namespace NeuRail.Core.Ontology;

/// <summary>
/// An immutable map from names to values that keeps the order the names were written in, so a document is written back
/// in the user's order (R2.19). Names compare exactly (ordinal, with case). Two maps are equal when they hold the same
/// names in the same order with equal values.
/// </summary>
/// <typeparam name="T">The values.</typeparam>
public sealed class OntologyMap<T> : IReadOnlyDictionary<string, T>, IEquatable<OntologyMap<T>>
{
    private readonly KeyValuePair<string, T>[] _items;
    private readonly Dictionary<string, int> _index;

    /// <summary>Creates a map from pairs in order.</summary>
    /// <param name="items">The pairs; a name may appear once.</param>
    /// <exception cref="ArgumentException">A name appears twice.</exception>
    public OntologyMap(IEnumerable<KeyValuePair<string, T>> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        _items = [.. items];
        _index = new Dictionary<string, int>(_items.Length, StringComparer.Ordinal);
        for (var i = 0; i < _items.Length; i++)
        {
            ArgumentNullException.ThrowIfNull(_items[i].Key, nameof(items));
            if (!_index.TryAdd(_items[i].Key, i))
            {
                throw new ArgumentException($"The name \"{_items[i].Key}\" appears twice.", nameof(items));
            }
        }
    }

    /// <summary>The empty map.</summary>
    public static OntologyMap<T> Empty { get; } = new([]);

    /// <inheritdoc />
    public int Count => _items.Length;

    /// <inheritdoc />
    public IEnumerable<string> Keys => _items.Select(item => item.Key);

    /// <inheritdoc />
    public IEnumerable<T> Values => _items.Select(item => item.Value);

    /// <inheritdoc />
    /// <exception cref="KeyNotFoundException">The map has no such name.</exception>
    public T this[string key] => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException($"No entry named \"{key}\".");

    /// <inheritdoc />
    public bool ContainsKey(string key) => _index.ContainsKey(key);

    /// <inheritdoc />
    public bool TryGetValue(string key, out T value)
    {
        if (_index.TryGetValue(key, out var at))
        {
            value = _items[at].Value;
            return true;
        }

        value = default!;
        return false;
    }

    /// <summary>The value of a name, or the default when the map has none.</summary>
    /// <param name="key">The name.</param>
    /// <returns>The value, or <see langword="default"/>.</returns>
    public T? Find(string key) => TryGetValue(key, out var value) ? value : default;

    /// <summary>A copy with a name set: replaced in place when present, added at the end otherwise.</summary>
    /// <param name="key">The name.</param>
    /// <param name="value">The value.</param>
    /// <returns>The new map.</returns>
    public OntologyMap<T> SetItem(string key, T value)
    {
        ArgumentNullException.ThrowIfNull(key);
        var items = _items.ToList();
        if (_index.TryGetValue(key, out var at))
        {
            items[at] = new(key, value);
        }
        else
        {
            items.Add(new(key, value));
        }

        return new(items);
    }

    /// <summary>A copy without a name.</summary>
    /// <param name="key">The name.</param>
    /// <returns>The new map; this map when it has no such name.</returns>
    public OntologyMap<T> Remove(string key) => ContainsKey(key) ? new(_items.Where(item => item.Key != key)) : this;

    /// <inheritdoc />
    public IEnumerator<KeyValuePair<string, T>> GetEnumerator() => ((IEnumerable<KeyValuePair<string, T>>)_items).GetEnumerator();

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <inheritdoc />
    public bool Equals(OntologyMap<T>? other)
    {
        if (other is null || other.Count != Count)
        {
            return false;
        }

        var comparer = EqualityComparer<T>.Default;
        for (var i = 0; i < _items.Length; i++)
        {
            if (_items[i].Key != other._items[i].Key || !comparer.Equals(_items[i].Value, other._items[i].Value))
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as OntologyMap<T>);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var item in _items)
        {
            hash.Add(item.Key, StringComparer.Ordinal);
        }

        return hash.ToHashCode();
    }
}

/// <summary>Builds <see cref="OntologyMap{T}"/>s.</summary>
public static class OntologyMap
{
    /// <summary>A map from pairs in order.</summary>
    /// <typeparam name="T">The values.</typeparam>
    /// <param name="items">The pairs; a name may appear once.</param>
    /// <returns>The map.</returns>
    public static OntologyMap<T> Of<T>(params IEnumerable<(string Key, T Value)> items) =>
        new(items.Select(item => new KeyValuePair<string, T>(item.Key, item.Value)));
}
