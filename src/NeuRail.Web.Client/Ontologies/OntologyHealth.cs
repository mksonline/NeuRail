using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>A health dot's colour (spec §5.3a): never shown by colour alone, always with its text.</summary>
public enum HealthLevel
{
    /// <summary>Described, no problems.</summary>
    Good,

    /// <summary>Drafts left, or warnings.</summary>
    Attention,

    /// <summary>Errors, or the ontology is missing.</summary>
    Problem,
}

/// <summary>A widget's ontology health: the dot's level and what to do next.</summary>
/// <param name="Level">The level.</param>
/// <param name="Text">What it means and what to do next.</param>
public sealed record OntologyHealth(HealthLevel Level, string Text)
{
    /// <summary>The health of a widget whose ontology field names <paramref name="name"/>.</summary>
    /// <param name="name">The ontology's name, or <see langword="null"/> when the field is empty.</param>
    /// <param name="summaries">The workspace's ontologies by name, or <see langword="null"/> while they load.</param>
    /// <returns>The health, or <see langword="null"/> when there is nothing to show.</returns>
    public static OntologyHealth? Of(string? name, IReadOnlyDictionary<string, OntologySummaryDto>? summaries)
    {
        if (name is null || summaries is null)
        {
            return null;
        }

        if (!summaries.TryGetValue(name, out var summary))
        {
            return new(HealthLevel.Problem, $"There's no ontology named {name}. Pick another, or create it in the field.");
        }

        return summary switch
        {
            { Errors: > 0 } => new(HealthLevel.Problem, $"{name} has {Count(summary.Errors, "error")}. Open the map to fix them."),
            { Things: 0 } => new(HealthLevel.Attention, $"{name} describes nothing yet. Open the map to draft things from the linked sources."),
            { Drafts: > 0 } => new(HealthLevel.Attention, $"{name} has {Count(summary.Drafts, "draft")} to confirm. Open the map and confirm or rename them."),
            { Warnings: > 0 } => new(HealthLevel.Attention, $"{name} has {Count(summary.Warnings, "warning")}. Open the map to see them."),
            _ => new(HealthLevel.Good, $"{name} is described and has no problems."),
        };
    }

    private static string Count(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";
}
