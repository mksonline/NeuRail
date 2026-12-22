using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>The kinds of value a detail can hold, in plain words.</summary>
public static class OntologyKinds
{
    /// <summary>The kinds to choose from: what the ontology writes, and what people read.</summary>
    public static IReadOnlyList<(string Range, string Words)> All { get; } =
    [
        ("string", "Text"),
        ("integer", "Whole number"),
        ("decimal", "Number"),
        ("date", "Date"),
        ("datetime", "Date and time"),
        ("boolean", "Yes or no"),
    ];

    /// <summary>A kind in plain words; one that isn't among <see cref="All"/> under its own name.</summary>
    /// <param name="range">What the ontology writes.</param>
    /// <returns>The words.</returns>
    public static string Words(string range) => All.FirstOrDefault(kind => kind.Range == range).Words ?? range;

    /// <summary>The kind a detail has, also when it leaves it to the ontology's default.</summary>
    /// <param name="document">The document.</param>
    /// <param name="slot">The detail.</param>
    /// <returns>What the ontology writes for it.</returns>
    public static string Of(OntologyDocument document, OntologySlot slot)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(slot);
        return slot.Range ?? document.DefaultRange ?? "string";
    }
}
