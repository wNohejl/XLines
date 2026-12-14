using System.Collections.Concurrent;

namespace XLines.Web.Components.Snippets;

/// <summary>
/// A value worked out once per key and shared across circuits: a concurrent dictionary that starts
/// again empty once it holds <see cref="Capacity"/> entries, which costs one more reading per key
/// and nothing else. For a pure function of its key that many renders ask for (a play's words);
/// not for anything that must be evicted in an order or expire by time.
/// </summary>
public sealed class BoundedCache<TKey, TValue>(int capacity)
    where TKey : notnull
{
    private readonly ConcurrentDictionary<TKey, TValue> _held = new();

    /// <summary>How many entries are held before the cache starts again.</summary>
    public int Capacity { get; } = capacity > 0 ? capacity : throw new ArgumentOutOfRangeException(nameof(capacity));

    /// <summary>How many entries are held now.</summary>
    public int Count => _held.Count;

    /// <summary>The value for <paramref name="key"/>: the one held, else <paramref name="read"/>'s, kept.</summary>
    public TValue Get(TKey key, Func<TKey, TValue> read)
    {
        ArgumentNullException.ThrowIfNull(read);

        if (_held.TryGetValue(key, out var value))
            return value;

        if (_held.Count >= Capacity)
            _held.Clear();

        return _held.GetOrAdd(key, read);
    }
}
