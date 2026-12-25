using System.Text.Json.Nodes;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Security;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.Logging;

namespace NeuRail.Engine;

/// <summary>
/// What a step did with artifacts (DEC-092): the node it keeps them under, the record of what it read, reused and
/// produced, and the line the Live Terminal shows for it.
/// </summary>
/// <param name="artifacts">The host's artifact workspace, or <see langword="null"/> when it keeps none.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">Logs a record that couldn't be written.</param>
internal sealed class ArtifactUses(IArtifactWorkspace? artifacts, TimeProvider time, ILogger logger)
{
    /// <summary>The host's artifact workspace, or <see langword="null"/>.</summary>
    public IArtifactWorkspace? Workspace => artifacts;

    /// <summary>
    /// The node a step keeps its artifacts under (DEC-092): defined by its type, version and filled properties, except
    /// its corrections (DEC-093), which apply after the frozen answers and so never make them again.
    /// </summary>
    /// <param name="widget">The widget.</param>
    /// <param name="state">The run.</param>
    /// <param name="project">The project the run belongs to.</param>
    /// <param name="filled">The widget's properties with their references filled.</param>
    /// <returns>The scope.</returns>
    public static ArtifactScope Scope(AnalyzedWidget widget, RunState state, RunProject project, JsonObject? filled) => new(
        state.WorkspaceId,
        project,
        widget.Id,
        widget.Label,
        widget.Descriptor.TypeId,
        widget.Descriptor.Version,
        ScopedArtifactStore.DefinitionHash(
            widget.Descriptor.TypeId,
            widget.Descriptor.Version,
            ScopedArtifactStore.WithoutCorrections(filled, widget.Descriptor.Properties.Where(property => property.Editor == Editors.Overrides).Select(property => property.Id))));

    /// <summary>Records what a step used and tells the Live Terminal, in that order.</summary>
    /// <param name="state">The run.</param>
    /// <param name="run">The run, workspace and widget ids.</param>
    /// <param name="widget">The widget.</param>
    /// <param name="loopKey">The frame item the step ran for, or <see langword="null"/>.</param>
    /// <param name="uses">What it read, reused and produced.</param>
    /// <returns>A task that ends when the uses are recorded.</returns>
    public async Task NoteAsync(RunState state, RunInfo run, AnalyzedWidget widget, string? loopKey, IReadOnlyList<(ArtifactRef Artifact, ArtifactRole Role)> uses)
    {
        await RecordAsync(state, run, widget, loopKey, uses).ConfigureAwait(false);
        Trace(state, widget, uses);
    }

    /// <summary>
    /// Tells the Live Terminal what a step touched (spec §10, DEC-093): one trace entry with the counts per role and the
    /// display ids under <see cref="ArtifactTrace"/>'s keys, one per line; nothing when the step used no artifact.
    /// </summary>
    private static void Trace(RunState state, AnalyzedWidget widget, IReadOnlyList<(ArtifactRef Artifact, ArtifactRole Role)> uses)
    {
        if (uses.Count == 0)
        {
            return;
        }

        var roles = new[] { (ArtifactRole.Read, ArtifactTrace.Read, "read"), (ArtifactRole.Reused, ArtifactTrace.Reused, "reused"), (ArtifactRole.Produced, ArtifactTrace.Produced, "produced") };
        var details = new Dictionary<string, string>(StringComparer.Ordinal);
        var counts = new List<string>();
        foreach (var (role, key, word) in roles)
        {
            var names = uses.Where(use => use.Role == role).Select(use => use.Artifact.Name).ToList();
            if (names.Count > 0)
            {
                counts.Add($"{word} {names.Count}");
                details[key] = SecretText.Redact(string.Join('\n', names.Take(ArtifactTrace.MaxIdsPerRole)), state.References.Secrets);
            }
        }

        state.Trace(widget.Id, TraceEntry.Create(TraceKind.Output, string.Join(" · ", counts), details));
    }

    /// <summary>Records what a step used (DEC-092); a failure to record is logged, never the step's failure.</summary>
    private async Task RecordAsync(RunState state, RunInfo run, AnalyzedWidget widget, string? loopKey, IReadOnlyList<(ArtifactRef Artifact, ArtifactRole Role)> uses)
    {
        if (uses.Count == 0 || artifacts is null)
        {
            return;
        }

        var at = time.GetUtcNow();
        var stepId = loopKey is { } item ? $"{widget.Id}#{item}" : widget.Id;
        try
        {
            await artifacts.RecordUsesAsync(state.WorkspaceId, [.. uses.Select(use => new ArtifactUse(run.RunId, stepId, use.Artifact.Id, use.Role, at))], CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            EngineLog.ArtifactUsesNotRecorded(logger, run.RunId, widget.Id, exception);
        }
    }
}
