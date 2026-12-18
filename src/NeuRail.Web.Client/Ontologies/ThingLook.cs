using MudBlazor;
using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>
/// How a thing looks on the map (spec §6, cards as characters): an icon chosen from what its name means, a readable
/// source name, and whether a detail counts as Confidential.
/// </summary>
public static class ThingLook
{
    private static readonly (string[] Words, string Icon)[] Meanings =
    [
        (["customer", "client", "person", "user", "employee", "member", "contact", "patient", "student", "account"], Icons.Material.Outlined.Person),
        (["invoice", "order", "payment", "receipt", "bill", "sale", "transaction", "purchase"], Icons.Material.Outlined.Receipt),
        (["contract", "document", "agreement", "policy", "report", "letter", "file"], Icons.Material.Outlined.Description),
        (["product", "item", "stock", "inventory", "sku", "part"], Icons.Material.Outlined.Inventory2),
        (["address", "city", "location", "region", "country", "site", "store", "branch"], Icons.Material.Outlined.Place),
        (["event", "meeting", "appointment", "visit", "booking", "schedule"], Icons.Material.Outlined.Event),
        (["company", "supplier", "vendor", "partner", "organization", "organisation"], Icons.Material.Outlined.Business),
        (["project", "task", "ticket", "case", "issue"], Icons.Material.Outlined.Assignment),
    ];

    private static readonly string[] SensitiveWords = ["email", "phone", "ssn", "sin_", "salary", "birth", "address", "card", "password", "token", "secret", "iban"];

    /// <summary>The icon for a thing's name.</summary>
    /// <param name="name">The name.</param>
    /// <returns>A Material icon.</returns>
    public static string Icon(string name) =>
        Meanings.FirstOrDefault(meaning => meaning.Words.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase))).Icon ?? Icons.Material.Outlined.Category;

    /// <summary>A source's name as people say it: <c>$store:Contracts</c> → "Contracts".</summary>
    /// <param name="source">The source.</param>
    /// <returns>The name.</returns>
    public static string SourceName(string? source) =>
        source is null ? "No source" : NeuRail.Core.References.ReferenceSyntax.Store.ReferencedNames(source) is [var store] ? store : source;

    /// <summary>
    /// Whether a detail counts as Confidential: it says so, or its name looks personal or secret (the server masks Peek
    /// the same way).
    /// </summary>
    /// <param name="name">The detail's name.</param>
    /// <param name="slot">The detail.</param>
    /// <returns><see langword="true"/> when its values are masked.</returns>
    public static bool IsConfidential(string name, OntologySlot slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        return slot.Annotation(OntologyAnnotations.Sensitivity) is { } label
            ? string.Equals(label, "confidential", StringComparison.OrdinalIgnoreCase)
            : SensitiveWords.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase)
                || (slot.Annotation(OntologyAnnotations.Column)?.Contains(word, StringComparison.OrdinalIgnoreCase) ?? false));
    }
}
