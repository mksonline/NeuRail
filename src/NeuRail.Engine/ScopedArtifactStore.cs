using System.Text.Json.Nodes;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;

namespace NeuRail.Engine;

/// <summary>
/// A step's <see cref="IArtifactStore"/> (DEC-092): the host's <see cref="IArtifactWorkspace"/> narrowed to the node that
/// defines the work. A widget's <see cref="ArtifactKey"/> becomes an operation key with the producer (type and version)
/// and the node's definition hash, so a property change gives new keys and two widgets never share one by accident.
/// Each use is recorded in <see cref="StepArtifacts"/>; a run's artifacts are capped in bytes. Each artifact kept is
/// labelled at least as high as the step (DEC-099, M13.4b), so widgets that know nothing of labels keep them right.
/// With <paramref name="refresh"/> (DEC-107) nothing kept is found by its key, so the widget does the work again and
/// what it keeps then is the current artifact; reading an artifact by its reference and listing still work.
/// </summary>
internal sealed class ScopedArtifactStore(
    IArtifactWorkspace workspace,
    ArtifactScope scope,
    StepArtifacts uses,
    RunArtifactBudget budget,
    Func<Sensitivity?>? stepLabel = null,
    bool refresh = false) : IArtifactStore
{
    /// <inheritdoc />
    public async Task<ArtifactRef?> TryGetAsync(ArtifactKey key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (refresh)
        {
            return null;
        }

        var found = await workspace.FindAsync(scope, OperationKey(scope, key), cancellationToken).ConfigureAwait(false);
        if (found is not null)
        {
            uses.Add(found, ArtifactRole.Reused);
        }

        return found;
    }

    /// <inheritdoc />
    public async Task<ArtifactRef?> PutAsync(ArtifactDraft draft, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (ArtifactNames.Problem(draft) is { } problem)
        {
            throw new ArgumentException(problem, nameof(draft));
        }

        if (!budget.TryTake(draft.Content.Length))
        {
            return null;
        }

        draft = Raised(draft, stepLabel?.Invoke());

        var kept = await workspace.PutAsync(scope, draft, draft.Key is { } key ? OperationKey(scope, key) : null, cancellationToken).ConfigureAwait(false);
        if (kept is not null)
        {
            uses.Add(kept, ArtifactRole.Produced);
        }

        return kept;
    }

    // A label is raised to the step's, never lowered.
    internal static ArtifactDraft Raised(ArtifactDraft draft, Sensitivity? label) =>
        label is { } step && (draft.Sensitivity is not { } own || own < step) ? draft with { Sensitivity = step } : draft;

    /// <inheritdoc />
    public async Task<Stream> OpenReadAsync(ArtifactRef artifact, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        var content = await workspace.OpenReadAsync(scope, artifact, cancellationToken).ConfigureAwait(false);
        uses.Add(artifact, ArtifactRole.Read);
        return content;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ArtifactRef>> ListAsync(ArtifactQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        return workspace.ListAsync(scope, query with { MaxResults = Math.Clamp(query.MaxResults, 1, ArtifactQuery.MaxResultsLimit) }, cancellationToken);
    }

    /// <summary>The operation key (spec §4): the widget's key with the producer and the node's definition hash.</summary>
    internal static string OperationKey(ArtifactScope scope, ArtifactKey key) => CanonicalJson.Hash(new JsonObject
    {
        ["producer"] = $"{scope.WidgetType}@{scope.WidgetVersion}",
        ["definition"] = scope.DefinitionHash,
        ["key"] = key.Value,
    });

    /// <summary>The properties without the corrections (DEC-093): a copy when there are any, else the same object.</summary>
    internal static JsonObject? WithoutCorrections(JsonObject? properties, IEnumerable<string> correctionIds)
    {
        var ids = correctionIds.Where(id => properties?.ContainsKey(id) == true).ToList();
        if (ids.Count == 0)
        {
            return properties;
        }

        // Nothing else set is the same definition as no properties at all.
        var copy = (JsonObject)properties!.DeepClone();
        ids.ForEach(id => copy.Remove(id));
        return copy.Count == 0 ? null : copy;
    }

    /// <summary>The hash of a node's definition: its type, version and filled properties (never key values).</summary>
    internal static string DefinitionHash(string type, int version, JsonObject? properties) => CanonicalJson.Hash(new JsonObject
    {
        ["type"] = type,
        ["version"] = version,
        ["properties"] = properties?.DeepClone(),
    });
}

/// <summary>The artifacts one step used, each once with its strongest role (produced, then reused, then read).</summary>
internal sealed class StepArtifacts
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, (ArtifactRef Artifact, ArtifactRole Role)> _uses = new(StringComparer.Ordinal);

    /// <summary>The uses, in the order first seen.</summary>
    public IReadOnlyList<(ArtifactRef Artifact, ArtifactRole Role)> Uses
    {
        get
        {
            lock (_lock)
            {
                return [.. _uses.Values];
            }
        }
    }

    /// <summary>Records a use; a read after a lookup or a write stays a reuse or a production.</summary>
    public void Add(ArtifactRef artifact, ArtifactRole role)
    {
        lock (_lock)
        {
            if (!_uses.TryGetValue(artifact.Id, out var known) || Rank(role) > Rank(known.Role))
            {
                _uses[artifact.Id] = (artifact, role);
            }
        }
    }

    private static int Rank(ArtifactRole role) => role switch
    {
        ArtifactRole.Produced => 2,
        ArtifactRole.Reused => 1,
        _ => 0,
    };
}

/// <summary>The bytes of artifacts a run may still keep (<see cref="EngineOptions.MaxArtifactBytesPerRun"/>).</summary>
internal sealed class RunArtifactBudget(long bytes)
{
    private long _left = bytes;

    /// <summary>Takes room for an artifact, or says there is none left.</summary>
    public bool TryTake(long size)
    {
        while (true)
        {
            var left = Interlocked.Read(ref _left);
            if (size > left)
            {
                return false;
            }

            if (Interlocked.CompareExchange(ref _left, left - size, left) == left)
            {
                return true;
            }
        }
    }
}
