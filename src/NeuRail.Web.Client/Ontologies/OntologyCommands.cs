using System.Text.RegularExpressions;
using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>A change a typed sentence proposes, shown on the map for the user to apply or reject.</summary>
/// <param name="Text">What it does, in plain words, such as "Rename cust_mstr to Customer".</param>
/// <param name="Apply">Makes the change.</param>
/// <param name="Things">The things it touches, to light them on the map.</param>
public sealed record OntologyProposal(string Text, Func<OntologyDocument, OntologyDocument> Apply, IReadOnlyList<string> Things);

/// <summary>
/// Edit by typing (spec §5.3a): a small fixed grammar that works offline. A sentence becomes a proposed change; nothing
/// changes until the user applies it. A helper model, when one is chosen, only rewrites sentences into this grammar,
/// so every change still passes through <see cref="Parse"/>.
/// </summary>
public static partial class OntologyCommands
{
    /// <summary>Examples the box shows.</summary>
    public static IReadOnlyList<string> Examples { get; } =
    [
        "call cust_mstr Customer",
        "Customer has many Invoice",
        "each Contract belongs to one Customer",
        "Customer is also called client, account holder",
        "Customer means one person or company that buys from us",
        "confirm Customer",
        "Customer.email is confidential",
    ];

    /// <summary>Reads one sentence.</summary>
    /// <param name="sentence">The sentence.</param>
    /// <param name="document">The document it refers to.</param>
    /// <returns>The proposal, or an explanation of why it wasn't understood.</returns>
    public static (OntologyProposal? Proposal, string? Problem) Parse(string sentence, OntologyDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var text = (sentence ?? string.Empty).Trim().TrimEnd('.', '!');
        if (text.Length == 0)
        {
            return (null, "Type a sentence, such as \"call cust_mstr Customer\".");
        }

        string? Thing(Match match, string group) => OntologyMapEdits.FindThing(document, match.Groups[group].Value);
        (OntologyProposal?, string?) Unknown(Match match, string group) => (null, $"The map has no thing called {match.Groups[group].Value}.");

        if (RenameLine().Match(text) is { Success: true } rename)
        {
            var from = Thing(rename, "old");
            var to = Capitalize(rename.Groups["new"].Value);
            return from is null ? Unknown(rename, "old")
                : !OntologyMapEdits.IsName(to) || (document.Classes.ContainsKey(to) && to != from) ? (null, $"{to} can't be a name here: use letters, digits and _, and a name no other thing has.")
                : (new OntologyProposal($"Rename {from} to {to}", doc => OntologyMapEdits.Rename(doc, from, to), [from]), null);
        }

        if (HasManyLine().Match(text) is { Success: true } many)
        {
            return Link(document, Thing(many, "owner"), Thing(many, "item"), many.Groups["owner"].Value, many.Groups["item"].Value);
        }

        if (BelongsLine().Match(text) is { Success: true } belongs)
        {
            return Link(document, Thing(belongs, "owner"), Thing(belongs, "item"), belongs.Groups["owner"].Value, belongs.Groups["item"].Value);
        }

        if (AliasLine().Match(text) is { Success: true } alias)
        {
            var thing = Thing(alias, "thing");
            var words = alias.Groups["words"].Value.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .SelectMany(word => word.StartsWith("and ", StringComparison.OrdinalIgnoreCase) ? [word[4..]] : new[] { word })
                .Where(word => word.Length is > 0 and <= 60)
                .ToList();
            return thing is null ? Unknown(alias, "thing")
                : words.Count == 0 ? (null, "Give the other words, separated by commas.")
                : (new OntologyProposal($"{thing} is also called {string.Join(", ", words)}", doc => OntologyMapEdits.AddAliases(doc, thing, words), [thing]), null);
        }

        if (MeansLine().Match(text) is { Success: true } means)
        {
            var thing = Thing(means, "thing");
            var meaning = Capitalize(means.Groups["text"].Value.Trim()) + ".";
            return thing is null ? Unknown(means, "thing")
                : (new OntologyProposal($"{thing}: {meaning}", doc => OntologyMapEdits.Describe(doc, thing, meaning[..Math.Min(meaning.Length, 200)]), [thing]), null);
        }

        if (ConfirmLine().Match(text) is { Success: true } confirm)
        {
            var thing = Thing(confirm, "thing");
            return thing is null ? Unknown(confirm, "thing") : (new OntologyProposal($"Confirm {thing}", doc => OntologyMapEdits.Confirm(doc, thing), [thing]), null);
        }

        if (ConfidentialLine().Match(text) is { Success: true } secret)
        {
            var thing = Thing(secret, "thing");
            var detail = secret.Groups["detail"].Value;
            return thing is null ? Unknown(secret, "thing")
                : !document.SlotNamesOf(thing).Contains(detail, StringComparer.Ordinal) ? (null, $"{thing} has no detail called {detail}.")
                : (new OntologyProposal($"Mark {thing}.{detail} Confidential", doc => OntologyMapEdits.MarkConfidential(doc, thing, detail), [thing]), null);
        }

        return (null, "The map didn't understand that. Try a sentence like the examples, or choose a helper model.");
    }

    private static (OntologyProposal?, string?) Link(OntologyDocument document, string? owner, string? item, string ownerWord, string itemWord) =>
        owner is null ? (null, $"The map has no thing called {ownerWord}.")
        : item is null ? (null, $"The map has no thing called {itemWord}.")
        : (new OntologyProposal(
            $"Each {item} belongs to one {owner}",
            doc => OntologyMapEdits.AddLink(doc, item, owner, LinkCardinality.One, null).Document,
            [item, owner]), null);

    private static string Capitalize(string word) => word.Length == 0 ? word : char.ToUpperInvariant(word[0]) + word[1..];

    [GeneratedRegex(@"^(?:call|rename)\s+(?<old>[\w.]+)\s+(?:to\s+|as\s+)?(?<new>\w+)$", RegexOptions.IgnoreCase)]
    private static partial Regex RenameLine();

    [GeneratedRegex(@"^(?:an?\s+|each\s+|one\s+)?(?<owner>\w+)\s+(?:can\s+)?(?:has|have)\s+(?:many|several)\s+(?<item>\w+)$", RegexOptions.IgnoreCase)]
    private static partial Regex HasManyLine();

    [GeneratedRegex(@"^(?:each|every|an?)\s+(?<item>\w+)\s+belongs\s+to\s+(?:one\s+|an?\s+)?(?<owner>\w+)$", RegexOptions.IgnoreCase)]
    private static partial Regex BelongsLine();

    [GeneratedRegex(@"^(?<thing>\w+)\s+is\s+also\s+called\s+(?<words>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex AliasLine();

    [GeneratedRegex(@"^(?<thing>\w+)\s+means\s+(?<text>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex MeansLine();

    [GeneratedRegex(@"^confirm\s+(?<thing>\w+)$", RegexOptions.IgnoreCase)]
    private static partial Regex ConfirmLine();

    [GeneratedRegex(@"^(?<thing>\w+)\.(?<detail>\w+)\s+is\s+confidential$", RegexOptions.IgnoreCase)]
    private static partial Regex ConfidentialLine();
}
