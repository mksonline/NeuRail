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
    private readonly Dictionary<string, LinkedListNode<LastStep>> _last = new(StringComparer.Ordinal);
    private readonly LinkedList<LastStep> _lastByAge = [];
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

    /// <summary>
    /// Says why a step that may come from the cache missed it (DEC-091): what differs from the parts the same widget's
    /// last step was keyed with, or <see cref="StepWhyKind.NoEarlierRun"/> when none is kept or nothing differs (its
    /// result expired or was evicted).
    /// </summary>
    /// <param name="widgetKey">The widget's step within its scope: project, workflow, widget id and frame item.</param>
    /// <param name="parts">The parts of the step's key now.</param>
    internal StepWhy WhyMissed(string widgetKey, IReadOnlyList<StepKeyPart> parts)
    {
        IReadOnlyList<StepKeyPart>? last = null;
        lock (_lock)
        {
            if (_last.TryGetValue(widgetKey, out var node) && _time.GetUtcNow() - node.Value.Stored < _lifetime)
            {
                last = node.Value.Parts;
            }
        }

        if (last is null)
        {
            return new StepWhy(StepWhyKind.NoEarlierRun);
        }

        var before = last.ToDictionary(part => part.Label, part => part.Hash, StringComparer.Ordinal);
        var now = parts.Select(part => part.Label).ToHashSet(StringComparer.Ordinal);
        List<string> changed =
        [
            .. parts.Where(part => !before.TryGetValue(part.Label, out var hash) || hash != part.Hash).Select(part => part.Label),
            .. last.Where(part => !now.Contains(part.Label)).Select(part => part.Label),
        ];
        return changed.Count == 0 ? new StepWhy(StepWhyKind.NoEarlierRun) : new StepWhy(StepWhyKind.Changed) { Changed = changed };
    }

    /// <summary>Keeps the parts a widget's step was keyed with, for the next step's <see cref="WhyMissed"/>.</summary>
    /// <param name="widgetKey">The widget's step within its scope.</param>
    /// <param name="parts">The parts of its key.</param>
    internal void RememberParts(string widgetKey, IReadOnlyList<StepKeyPart> parts)
    {
        lock (_lock)
        {
            if (_last.TryGetValue(widgetKey, out var existing))
            {
                _last.Remove(widgetKey);
                _lastByAge.Remove(existing);
            }

            while (_last.Count >= _capacity)
            {
                _last.Remove(_lastByAge.First!.Value.WidgetKey);
                _lastByAge.RemoveFirst();
            }

            _last.Add(widgetKey, _lastByAge.AddLast(new LastStep(widgetKey, parts, _time.GetUtcNow())));
        }
    }

    private void Remove(LinkedListNode<Entry> node)
    {
        _entries.Remove(node.Value.Key);
        _byAge.Remove(node);
    }

    private sealed record Entry(string Key, CachedStep Step, DateTimeOffset Stored);

    private sealed record LastStep(string WidgetKey, IReadOnlyList<StepKeyPart> Parts, DateTimeOffset Stored);
}

/// <summary>What a step produced: its outputs by port id (immutable values, shared read-only) and its published results.</summary>
/// <param name="Outputs">The output values by port id.</param>
/// <param name="Published">The results it published, already redacted.</param>
internal sealed record CachedStep(IReadOnlyDictionary<string, object> Outputs, IReadOnlyList<ResultPublished> Published)
{
    /// <summary>What it read from stores (DEC-092): it is reused only while each read is as it was.</summary>
    public IReadOnlyList<SourceRead> Reads { get; init; } = [];

    /// <summary>Its label when it ran (DEC-099): reused only while its stores and upstream steps give the same.</summary>
    public Core.Data.Sensitivity? Label { get; init; }

    /// <summary>The artifacts it used, recorded as reused when the step is (DEC-092).</summary>
    public IReadOnlyList<Core.Artifacts.ArtifactRef> Artifacts { get; init; } = [];

    /// <summary>The issues it reported (Q7), raised again when the step is reused.</summary>
    public IReadOnlyList<Core.Validation.ValidationIssue> Reported { get; init; } = [];
}
