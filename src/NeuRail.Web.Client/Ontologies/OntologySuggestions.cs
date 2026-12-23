using System.Globalization;
using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>
/// What Check on data suggests (spec §5.7), as the editor shows and accepts it. A suggestion isn't in the ontology until it
/// is accepted, isn't stored, and goes when what it names changes; a dismissed one is remembered in the picture.
/// </summary>
public static class OntologySuggestions
{
    /// <summary>The suggestions to show.</summary>
    /// <param name="report">What Check on data found; <see langword="null"/> before the first.</param>
    /// <param name="layout">The picture, which remembers the dismissed ones.</param>
    /// <param name="document">The ontology.</param>
    /// <returns>The suggestions, best first.</returns>
    public static IReadOnlyList<OntologySuggestion> Open(OntologySampleReport? report, OntologyLayout layout, OntologyDocument? document)
    {
        ArgumentNullException.ThrowIfNull(layout);

        // Pictures saved before remember them by name.
        return report is null ? []
            : [.. report.Suggestions.Where(each => !layout.Dismissed.Contains(each.Key) && (document is null || layout.Dismissed.Count == 0 || !layout.Dismissed.Contains(KeyOf(each, document))))];
    }

    /// <summary>What a dismissed suggestion is remembered by: the columns it is about, so renaming a thing or a detail doesn't bring it back.</summary>
    /// <param name="suggestion">The suggestion.</param>
    /// <param name="document">The ontology.</param>
    /// <returns>The key; by name when a thing reads no table.</returns>
    public static string KeyOf(OntologySuggestion suggestion, OntologyDocument document)
    {
        ArgumentNullException.ThrowIfNull(suggestion);
        ArgumentNullException.ThrowIfNull(document);
        if (GraphLayout.Of(document, suggestion.Thing) is not { } thing || document.SlotOf(suggestion.Thing, suggestion.Detail) is not { } slot)
        {
            return suggestion.Key;
        }

        var target = suggestion.Target is { } name ? GraphLayout.Of(document, name) : string.Empty;
        return target is null ? suggestion.Key : $"{suggestion.Kind}:{thing}.{OntologyNames.ColumnOf(suggestion.Detail, slot).ToUpperInvariant()}:{target}";
    }

    /// <summary>Whether a suggestion still stands: what it names is there and reads what it read, and nobody has done what it proposes.</summary>
    /// <param name="suggestion">The suggestion.</param>
    /// <param name="document">The ontology now.</param>
    /// <param name="checkedOn">The ontology whose values were looked at.</param>
    /// <returns><see langword="true"/> when it can still be accepted.</returns>
    public static bool Stands(OntologySuggestion suggestion, OntologyDocument document, OntologyDocument checkedOn)
    {
        ArgumentNullException.ThrowIfNull(suggestion);
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(checkedOn);
        if (!Same(suggestion.Thing, suggestion.Detail) || document.SlotOf(suggestion.Thing, suggestion.Detail)!.Identifier == true
            || ThingLook.IsConfidential(suggestion.Detail, document.SlotOf(suggestion.Thing, suggestion.Detail)!))
        {
            return false;
        }

        return suggestion.Kind switch
        {
            OntologySuggestionKind.Identifier => document.IdentifierOf(suggestion.Thing) is null,
            OntologySuggestionKind.ThingFromColumn => OntologyMapEdits.WhyNotAThing(document, suggestion.Thing, suggestion.Detail) is null,
            _ => suggestion.Target is { } target && (suggestion.NeedsIdentifier ?? checkedOn.IdentifierOf(target)) is { } id && Same(target, id)
                && (document.IdentifierOf(target) is { } now ? now == id : suggestion.NeedsIdentifier is not null),
        };

        // The detail is there, is no link, and reads the column it read.
        bool Same(string thing, string detail) =>
            document.Classes.ContainsKey(thing) && checkedOn.Classes.ContainsKey(thing) && Nullable.Equals(document.HomeOf(thing), checkedOn.HomeOf(thing))
            && document.SlotNamesOf(thing).Contains(detail, StringComparer.Ordinal) && document.SlotOf(thing, detail) is { } slot && !document.IsLink(slot)
            && checkedOn.SlotOf(thing, detail) is { } was && OntologyNames.ColumnOf(detail, slot) == OntologyNames.ColumnOf(detail, was);
    }

    /// <summary>A suggestion as a question with its counts, such as "Designation has 6 values across 60 rows: make it a thing?".</summary>
    /// <param name="suggestion">The suggestion.</param>
    /// <param name="document">The ontology.</param>
    /// <returns>The question.</returns>
    public static string Sentence(OntologySuggestion suggestion, OntologyDocument document)
    {
        ArgumentNullException.ThrowIfNull(suggestion);
        ArgumentNullException.ThrowIfNull(document);
        return suggestion.Kind switch
        {
            OntologySuggestionKind.Identifier => Text($"{suggestion.Detail} is different on all {suggestion.Checked:N0} rows: is it the ID?"),
            OntologySuggestionKind.ThingFromColumn => Text($"{suggestion.Detail} has {suggestion.Distinct:N0} values across {suggestion.Checked:N0} rows: make it a thing?"),
            _ => Text($"{suggestion.Matched:N0} of {suggestion.Checked:N0} {suggestion.Detail} values are {A(suggestion.NeedsIdentifier ?? document.IdentifierOf(suggestion.Target!) ?? "ID")}: does {A(suggestion.Thing)} link to {A(suggestion.Target!)}?{(suggestion.NeedsIdentifier is { } id ? $" {id} becomes the ID." : string.Empty)}"),
        };
    }

    /// <summary>What accepting it does, for the Undo button.</summary>
    /// <param name="suggestion">The suggestion.</param>
    /// <returns>The words.</returns>
    public static string What(OntologySuggestion suggestion)
    {
        ArgumentNullException.ThrowIfNull(suggestion);
        return suggestion.Kind switch
        {
            OntologySuggestionKind.Identifier => $"Make {suggestion.Detail} the ID of {suggestion.Thing}",
            OntologySuggestionKind.ThingFromColumn => $"Make {suggestion.Detail} a thing",
            _ => $"Link {suggestion.Thing} to {suggestion.Target} on {suggestion.Detail}",
        };
    }

    /// <summary>Does what a suggestion proposes, and confirms what it made: the values were looked at.</summary>
    /// <param name="document">The ontology.</param>
    /// <param name="suggestion">The suggestion.</param>
    /// <returns>The new ontology and what to select: the thing, or the link.</returns>
    /// <exception cref="ArgumentException">The ontology can't take it any more.</exception>
    public static (OntologyDocument Document, OntologySelection Made) Accept(OntologyDocument document, OntologySuggestion suggestion)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(suggestion);
        switch (suggestion.Kind)
        {
            case OntologySuggestionKind.Identifier:
                return (OntologyMapEdits.SetIdentifier(document, suggestion.Thing, suggestion.Detail), OntologySelection.OfThing(suggestion.Thing));
            case OntologySuggestionKind.ThingFromColumn:
                (document, var made, var held) = OntologyMapEdits.AddColumnThing(document, suggestion.Thing, suggestion.Detail);
                return (OntologyMapEdits.ConfirmLink(OntologyMapEdits.Confirm(document, made), suggestion.Thing, held, null), OntologySelection.OfThing(made));
            default:
                if (suggestion.NeedsIdentifier is { } id && document.IdentifierOf(suggestion.Target!) is null)
                {
                    document = OntologyMapEdits.SetIdentifier(document, suggestion.Target!, id);
                }

                (document, var link) = OntologyMapEdits.AddLink(document, suggestion.Thing, suggestion.Target!, LinkCardinality.One, suggestion.Detail);
                return (OntologyMapEdits.ConfirmLink(document, suggestion.Thing, link, (double)suggestion.Matched / suggestion.Checked), OntologySelection.OfLink(suggestion.Thing, link));
        }
    }

    private static string A(string name) => $"{(name is [var first, ..] && "AEIOU".Contains(char.ToUpperInvariant(first), StringComparison.Ordinal) ? "an" : "a")} {name}";

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
