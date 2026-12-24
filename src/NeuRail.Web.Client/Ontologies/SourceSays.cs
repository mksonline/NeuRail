using NeuRail.Core.Data;
using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>
/// What people said on a source that counts on a map (R6.12), as sentences for the panel: the difference between what the
/// map says and what a run uses, so it can't say anything a run doesn't do.
/// </summary>
public static class SourceSays
{
    /// <summary>What counts for a thing.</summary>
    /// <param name="map">The ontology.</param>
    /// <param name="used">The ontology as a run uses it.</param>
    /// <param name="thing">The thing.</param>
    /// <returns>The sentences; none when its source adds nothing.</returns>
    public static IReadOnlyList<string> Of(OntologyDocument map, OntologyDocument used, string thing)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(used);
        var (says, counts) = (map.Classes[thing], used.Classes[thing]);
        var source = Name(map, thing);
        var said = new List<string>();
        Words(said, source, (says.Description, says.Aliases), (counts.Description, counts.Aliases));
        return said;
    }

    /// <summary>What counts for a detail.</summary>
    /// <param name="map">The ontology.</param>
    /// <param name="used">The ontology as a run uses it.</param>
    /// <param name="thing">The thing.</param>
    /// <param name="detail">The detail.</param>
    /// <returns>The sentences; none when its source adds nothing.</returns>
    public static IReadOnlyList<string> Of(OntologyDocument map, OntologyDocument used, string thing, string detail)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(used);
        if (map.SlotOf(thing, detail) is not { } says || used.SlotOf(thing, detail) is not { } counts)
        {
            return [];
        }

        var source = Name(map, thing);
        var said = new List<string>();
        if (IsOff(map, used, thing, detail))
        {
            said.Add($"{source} turned this off, so Chat and joined tables leave it out. It is turned on again there, with the Ontology button of a Data Table that reads it.");
        }

        if (OntologySensitivity.Label(counts) is { } label && label != OntologySensitivity.Label(says))
        {
            said.Add(label == Sensitivity.Confidential
                ? $"{source} says this is Confidential, so it stays masked here. It is changed there, with the Ontology button of a Data Table that reads it."
                : $"{source} says this may be shown{(Reason(counts) is { } reason ? $": {reason}" : string.Empty)}.");
        }

        Words(said, source, (says.Description, says.Aliases), (counts.Description, counts.Aliases));
        return said;
    }

    /// <summary>Whether a thing's source turned it off though the map uses it.</summary>
    /// <param name="map">The ontology.</param>
    /// <param name="used">The ontology as a run uses it.</param>
    /// <param name="thing">The thing.</param>
    /// <returns><see langword="true"/> when only the source can turn it on.</returns>
    public static bool IsOff(OntologyDocument map, OntologyDocument used, string thing) =>
        map.Classes[thing].IsConfirmed && !used.Classes[thing].IsConfirmed;

    /// <summary>Whether a detail's or a link's column was turned off on its source though the map uses it.</summary>
    /// <param name="map">The ontology.</param>
    /// <param name="used">The ontology as a run uses it.</param>
    /// <param name="thing">The thing.</param>
    /// <param name="detail">The detail or link.</param>
    /// <returns><see langword="true"/> when only the source can turn it on.</returns>
    public static bool IsOff(OntologyDocument map, OntologyDocument used, string thing, string detail) =>
        !IsDraft(map.SlotOf(thing, detail)) && IsDraft(used.SlotOf(thing, detail));

    /// <summary>The name of a thing's source, as the sentences say it.</summary>
    /// <param name="map">The ontology.</param>
    /// <param name="thing">The thing.</param>
    /// <returns>The name.</returns>
    public static string Name(OntologyDocument map, string thing) => ThingLook.SourceName(map.Classes[thing].Annotation(OntologyAnnotations.Source));

    private static bool IsDraft(OntologySlot? slot) =>
        string.Equals(slot?.Annotation(OntologyAnnotations.Status), OntologyAnnotations.Draft, StringComparison.OrdinalIgnoreCase);

    private static string? Reason(OntologySlot slot) =>
        slot.Annotations.Find(OntologyAnnotations.SensitivityOverride)?.Entries.Find("reason")?.Text?.Trim() is { Length: > 0 } reason ? reason : null;

    private static void Words(List<string> said, string source, (string? Text, IReadOnlyList<string> Aliases) says, (string? Text, IReadOnlyList<string> Aliases) counts)
    {
        if (counts.Text is { } text && text != says.Text)
        {
            said.Add($"{source} says: {text}");
        }

        if (counts.Aliases.Except(says.Aliases, StringComparer.Ordinal).ToList() is { Count: > 0 } also)
        {
            said.Add($"{source} also calls it {string.Join(", ", also)}.");
        }
    }
}
