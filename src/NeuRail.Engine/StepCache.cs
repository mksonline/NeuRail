using NeuRail.Core.Runs;

namespace NeuRail.Engine;

/// <summary>
/// The step cache (R1.47 step 4, DEC-044): a widget's outputs and published results by a hash of its workspace, type,
/// version, properties, input settings and input values. In memory, bounded by <see cref="EngineOptions.StepCacheSize"/>
/// (oldest dropped first) and <see cref="EngineOptions.StepCacheMinutes"/>. Register it once per host; it is thread-safe.
/// </summary>
public sealed class StepCache
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, LinkedListNode<Entry>> _entries = new(StringComparer.Ordinal);
    private readonly LinkedList<Entry> _byAge = [];
    private readonly TimeProvider _time;
    private readonly int _capacity;
    private readonly TimeSpan _lifetime;

    /// <summary>Creates an empty cache.</summary>
    /// <param name="timeProvider">The clock that ages entries.</param>
    /// <param name="options">The cache size and lifetime.</param>
    /// <exception cref="ArgumentOutOfRangeException">The size or lifetime in <paramref name="options"/> is below 1.</exception>
    public StepCache(TimeProvider timeProvider, EngineOptions options)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.StepCacheSize, 1, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(options.StepCacheMinutes, 1, nameof(options));
        _time = timeProvider;
        _capacity = options.StepCacheSize;
        _lifetime = TimeSpan.FromMinutes(options.StepCacheMinutes);
    }

    /// <summary>How many steps the cache holds, expired ones included until they are looked up or pushed out.</summary>
    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>Finds a cached step that hasn't expired.</summary>
    internal bool TryGet(string key, out CachedStep step)
    {
        lock (_lock)
        {
            if (_entries.TryGetValue(key, out var node))
            {
                if (_time.GetUtcNow() - node.Value.Stored < _lifetime)
                {
                    step = node.Value.Step;
                    return true;
                }

                Remove(node);
            }
        }

        step = null!;
        return false;
    }

    /// <summary>Stores a step, replacing an older one with the same key and dropping the oldest when full.</summary>
    internal void Set(string key, CachedStep step)
    {
        lock (_lock)
        {
            if (_entries.TryGetValue(key, out var existing))
            {
                Remove(existing);
            }

            while (_entries.Count >= _capacity)
            {
                Remove(_byAge.First!);
            }

            _entries.Add(key, _byAge.AddLast(new Entry(key, step, _time.GetUtcNow())));
        }
    }

    private void Remove(LinkedListNode<Entry> node)
    {
        _entries.Remove(node.Value.Key);
        _byAge.Remove(node);
    }

    private sealed record Entry(string Key, CachedStep Step, DateTimeOffset Stored);
}

/// <summary>What a step produced: its outputs by port id (immutable values, shared read-only) and its published results.</summary>
/// <param name="Outputs">The output values by port id.</param>
/// <param name="Published">The results it published, already redacted.</param>
internal sealed record CachedStep(IReadOnlyDictionary<string, object> Outputs, IReadOnlyList<ResultPublished> Published);
