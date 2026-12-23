using NeuRail.Core.Validation;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>
/// The "Why?" behind each ontology problem (spec §5.3a): one or two sentences on why it matters, in plain words. The
/// problem's own recommendation is the fix; this says why the fix is worth making.
/// </summary>
public static class OntologyWhy
{
    private static readonly Dictionary<string, string> Reasons = new(StringComparer.Ordinal)
    {
        [IssueCodes.OntologyUnreadable] = "NeuRail can't read the text at all, so the map and the checks can't see any of it.",
        [IssueCodes.OntologyUnsupportedKey] = "NeuRail keeps keys it doesn't know and writes them back, but it doesn't act on them, so they change nothing.",
        [IssueCodes.OntologyYamlFeature] = "Anchors, aliases and tags have no JSON form, so switching to JSON would lose them. Plain keys and values switch both ways unchanged.",
        [IssueCodes.OntologyCommentNotKept] = "Comments aren't part of the data, so the map and JSON can't keep them. A description travels with the thing.",
        [IssueCodes.OntologyWrongType] = "Each key expects one kind of value, such as yes/no or a list. Another kind can't be read the way you meant.",
        [IssueCodes.OntologyTooLarge] = "Very large ontologies slow every check and every prompt. The caps keep the editor quick and the model's context small.",
        [IssueCodes.OntologyDuplicateKey] = "When a key appears twice, only one can win, and which one depends on the reader. Keep one.",
        [IssueCodes.OntologyNotAMapping] = "This place holds named entries, so a list or a single value there can't be read.",
        [IssueCodes.OntologyInvalidPattern] = "A pattern that isn't a valid expression can't check any value, so it would let anything through.",
        [IssueCodes.OntologyUndefinedRange] = "A detail's range says what it holds. A range nobody defined is usually a typo, so the link or type it meant is lost.",
        [IssueCodes.OntologyUndefinedSlot] = "A thing lists a detail that isn't described anywhere, so NeuRail doesn't know what it holds.",
        [IssueCodes.OntologyUndefinedClass] = "Something refers to a thing that isn't on the map, so that reference leads nowhere.",
        [IssueCodes.OntologyUndefinedImport] = "An import names an ontology this workspace doesn't have, so its things are missing here.",
        [IssueCodes.OntologyDuplicateName] = "Two things with one name can't be told apart in a question or a query.",
        [IssueCodes.OntologyLinkWithoutIdentifier] = "A link matches values against the target's identifier. Without one, nothing says which row a value points to.",
        [IssueCodes.OntologyUnknownSource] = "The thing says it lives in a source this workspace doesn't have, so it can't be read or checked.",
        [IssueCodes.OntologyUnknownColumn] = "The source has no such column, so reading this detail would fail.",
        [IssueCodes.OntologySecret] = "An ontology is shared and exported. A secret or connection string in it would travel everywhere it goes.",
        [IssueCodes.OntologyInvalidName] = "Names become words in queries and prompts, so they keep to letters, digits and _.",
        [IssueCodes.OntologyUsageWithoutSlot] = "slot_usage refines a detail the thing lists. This one isn't listed, so the refinement applies to nothing.",
        [IssueCodes.OntologyInvalidAnnotation] = "NeuRail reads its own neurail.* notes to know where data lives. A value it can't read is ignored.",
        [IssueCodes.OntologyRepeatedItem] = "The same entry twice in a list says nothing new and usually hides a typo.",
        [IssueCodes.OntologyCardinalityConflict] = "Two places disagree on how many values a detail holds, so a question could be answered either way.",
        [IssueCodes.OntologyInheritanceCycle] = "Things that are each other's kind never end, so their details can't be worked out.",
        [IssueCodes.OntologyImportCycle] = "Ontologies that import each other never finish loading.",
        [IssueCodes.OntologyMinAboveMax] = "At least more than at most can never be true, so every row would break the rule.",
        [IssueCodes.OntologyTypeMismatch] = "Joining a number to text matches nothing, or matches the wrong rows, so answers across sources would be wrong.",
        [IssueCodes.OntologyTwoIdentifiers] = "An identifier says which row is which. Two of them can disagree about that.",
        [IssueCodes.OntologyAliasReused] = "When one word means two things, a question using it can't be routed to the right source.",
        [IssueCodes.OntologyIdentifierMultivalued] = "An identifier must point to one row, so it can't hold a list.",
        [IssueCodes.OntologyValuesOfWithoutTable] = "A thing made from a column is that column's values. Without a source and a table, nobody knows where the column is.",
        [IssueCodes.OntologyValuesOfShape] = "A thing made from a column, such as a job title, is one value and nothing else. Its other facts belong to the thing whose rows hold the column.",
        [IssueCodes.OntologyTitleInvalid] = "The title is what the arrow says on the map and in what Chat is told, so it has to be a few words on one line.",
        [IssueCodes.OntologyIdentifierNotUnique] = "An identifier says which row is which. When two rows share one, or a row has none, a link can find the wrong row or miss it.",
        [IssueCodes.OntologySelfLinkLoop] = "Two rows that lead back to each other, such as two people who report to each other, usually mean a mistake in the data. A question that follows the chain would never end.",
        [IssueCodes.OntologySampleRuleBroken] = "Real rows break a rule the map states. Answers that rely on the rule would be wrong for those rows.",
        [IssueCodes.OntologyLinkOverlapLow] = "Most values don't find their match, so a join on this link would drop most rows. It may be matched on the wrong detail.",
        [IssueCodes.OntologySampleUnreadable] = "NeuRail couldn't read this source just now, so this thing wasn't checked against real data.",
    };

    /// <summary>The reason behind a problem code.</summary>
    /// <param name="code">The FCH code.</param>
    /// <returns>One or two sentences, or a general reason for codes without their own.</returns>
    public static string Explain(string? code) =>
        code is not null && Reasons.TryGetValue(code, out var reason)
            ? reason
            : "NeuRail checks every change so that queries and Chat only rely on what's described correctly.";
}
