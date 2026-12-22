using System.Text.RegularExpressions;
using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>A change a typed sentence proposes, shown on the map for the user to apply or reject.</summary>
/// <param name="Text">What it does, in plain words, such as "Rename cust_mstr to Customer".</param>
/// <param name="Apply">Makes the change.</param>
/// <param name="Things">The things it touches, to light them on the map.</param>
public sealed record OntologyProposal(string Text, Func<OntologyDocument, OntologyDocument> Apply, IReadOnlyList<string> Things)
{
    /// <summary>Names it on the map for as long as it waits, so an answer can only reach the one it was given to.</summary>
    public Guid Id { get; } = Guid.NewGuid();
}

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
        "an Invoice is paid by one Customer",
        "id identifies Customer",
        "amount is also called total",
        "make Invoice.amount a thing",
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
            var thing = alias.Groups["owner"].Success ? null : Thing(alias, "thing");
            var words = alias.Groups["words"].Value.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .SelectMany(word => word.StartsWith("and ", StringComparison.OrdinalIgnoreCase) ? [word[4..]] : new[] { word })
                .Where(word => word.Length is > 0 and <= 60)
                .ToList();
            // A thing's name comes first; what no thing is called can be a detail's.
            return words.Count == 0 ? (null, "Give the other words, separated by commas.")
                : thing is null ? OfDetail(document, alias, "thing", (owner, detail) => new OntologyProposal(
                    $"{owner}'s {detail} is also called {string.Join(", ", words)}",
                    doc => OntologyMapEdits.SetSlot(doc, owner, detail, slot => slot with { Aliases = [.. OntologyMapEdits.Words(slot.Aliases.Concat(words))] }), [owner]))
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

        // Read after the sentences above, so those keep their meaning.
        if (IdentifiesLine().Match(text) is { Success: true } identifies)
        {
            return Thing(identifies, "owner") is not { } owner ? Unknown(identifies, "owner")
                : OfDetail(document, identifies, "detail", (thing, detail) => new OntologyProposal(
                    $"{detail} is the ID of {thing}{(document.SlotNamesOf(thing).FirstOrDefault(name => name != detail && document.SlotOf(thing, name)?.Identifier == true) is { } now ? $", in place of {now}" : string.Empty)}", doc => OntologyMapEdits.SetIdentifier(doc, thing, detail), [thing]), owner);
        }

        if (MakeLine().Match(text) is { Success: true } make)
        {
            var (made, why) = OfDetail(document, make, "detail", (thing, detail) => new OntologyProposal(
                $"Make {thing}'s {detail} a thing", doc => OntologyMapEdits.AddColumnThing(doc, thing, detail).Document, [thing]));
            return made is not null && Refusal(document, made) is { } reason ? (null, reason) : (made, why);
        }

        if (WordedLine().Match(text) is { Success: true } worded)
        {
            return Worded(document, worded);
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

    // "an employee reports to an employee": it words the one link there is without a wording, or else draws a link with it.
    private static (OntologyProposal?, string?) Worded(OntologyDocument document, Match match)
    {
        if (OntologyMapEdits.FindThing(document, match.Groups["item"].Value) is not { } item)
        {
            return (null, $"The map has no thing called {match.Groups["item"].Value}.");
        }

        if (OntologyMapEdits.FindThing(document, match.Groups["owner"].Value) is not { } owner)
        {
            return (null, $"The map has no thing called {match.Groups["owner"].Value}.");
        }

        var wording = Regex.Replace(match.Groups["wording"].Value.Trim(), @"\s+", " ");
        if (wording.Length > OntologyLimits.MaxTitleLength)
        {
            return (null, $"A link's words can be {OntologyLimits.MaxTitleLength} characters long.");
        }

        var links = OntologyMapEdits.Links(document).Where(link => link.Thing == item && link.Target == owner).ToList();
        if (links.Exists(link => string.Equals(link.Title, wording, StringComparison.OrdinalIgnoreCase)))
        {
            return (null, $"The map says that already: {item} {wording} {owner}.");
        }

        var many = match.Groups["many"].Value.ToUpperInvariant() is "MANY" or "SEVERAL" ? LinkCardinality.Many : LinkCardinality.One;
        if (links is [{ Title: null } plain])
        {
            return (new OntologyProposal($"Say that each {item} {wording} {(plain.Cardinality == LinkCardinality.Many ? "many" : "one")} {owner}",
                doc => OntologyMapEdits.SetSlot(doc, item, plain.Name, slot => slot with { Title = wording }), [item, owner]), null);
        }

        var proposal = new OntologyProposal(
            $"Each {item} {wording} {(many == LinkCardinality.Many ? "many" : "one")} {owner}",
            doc =>
            {
                (doc, var link) = OntologyMapEdits.AddLink(doc, item, owner, many, null);
                return OntologyMapEdits.SetSlot(doc, item, link, slot => slot with { Title = wording });
            },
            [item, owner]);
        return Refusal(document, proposal) is { } reason ? (null, reason) : (proposal, null);
    }

    // Why the map can't take a proposal, said now rather than when someone applies it.
    private static string? Refusal(OntologyDocument document, OntologyProposal proposal)
    {
        try
        {
            _ = proposal.Apply(document);
            return null;
        }
        catch (ArgumentException exception)
        {
            return exception.Message;
        }
    }

    // A detail by its name or its column, on the thing the sentence names or on the only one that has it.
    private static (OntologyProposal?, string?) OfDetail(OntologyDocument document, Match match, string group, Func<string, string, OntologyProposal> propose, string? on = null)
    {
        var word = match.Groups[group].Value;
        if (on is null && match.Groups["owner"] is { Success: true } owner)
        {
            on = OntologyMapEdits.FindThing(document, owner.Value);
            if (on is null)
            {
                return (null, $"The map has no thing called {owner.Value}.");
            }
        }

        var found = document.Classes.Keys.Where(thing => on is null ? document.ValuesOf(thing) is null : thing == on)
            .Select(thing => (thing, detail: document.SlotNamesOf(thing).FirstOrDefault(name => OntologyNames.Same(name, word))
                ?? document.SlotNamesOf(thing).FirstOrDefault(name => document.SlotOf(thing, name) is { } slot && OntologyNames.Same(OntologyMapEdits.ColumnOf(name, slot), word))))
            .Where(each => each.detail is not null).ToList();
        return found switch
        {
            [var only] => (propose(only.thing, only.detail!), null),
            [] => (null, on is null ? $"The map has no thing called {word}, and no detail either." : $"{on} has no detail called {word}."),
            [var first, ..] => (null, $"{found.Count} things have a detail called {word}. Say which, such as {first.thing}.{first.detail}."),
        };
    }

    private static string Capitalize(string word) => word.Length == 0 ? word : char.ToUpperInvariant(word[0]) + word[1..];

    [GeneratedRegex(@"^(?:call|rename)\s+(?<old>[\w.]+)\s+(?:to\s+|as\s+)?(?<new>\w+)$", RegexOptions.IgnoreCase)]
    private static partial Regex RenameLine();

    [GeneratedRegex(@"^(?:an?\s+|each\s+|one\s+)?(?<owner>\w+)\s+(?:can\s+)?(?:has|have)\s+(?:many|several)\s+(?<item>\w+)$", RegexOptions.IgnoreCase)]
    private static partial Regex HasManyLine();

    [GeneratedRegex(@"^(?:each|every|an?)\s+(?<item>\w+)\s+belongs\s+to\s+(?:one\s+|an?\s+)?(?<owner>\w+)$", RegexOptions.IgnoreCase)]
    private static partial Regex BelongsLine();

    [GeneratedRegex(@"^(?:(?<owner>\w+)\.)?(?<thing>\w+)\s+is\s+also\s+called\s+(?<words>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex AliasLine();

    [GeneratedRegex(@"^(?<thing>\w+)\s+means\s+(?<text>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex MeansLine();

    [GeneratedRegex(@"^confirm\s+(?<thing>\w+)$", RegexOptions.IgnoreCase)]
    private static partial Regex ConfirmLine();

    [GeneratedRegex(@"^(?<thing>\w+)\.(?<detail>\w+)\s+is\s+confidential$", RegexOptions.IgnoreCase)]
    private static partial Regex ConfidentialLine();

    [GeneratedRegex(@"^(?<detail>\w+)\s+identifies\s+(?:an?\s+|each\s+|one\s+|every\s+)?(?<owner>\w+)$", RegexOptions.IgnoreCase)]
    private static partial Regex IdentifiesLine();

    [GeneratedRegex(@"^make\s+(?:(?<owner>\w+)\.)?(?<detail>\w+)\s+a\s+thing$", RegexOptions.IgnoreCase)]
    private static partial Regex MakeLine();

    [GeneratedRegex(@"^(?:an?|each|every)\s+(?<item>\w+)\s+(?<wording>\w[\w'-]*(?:\s+[\w'-]+)*?)\s+(?<many>an?|one|many|several)\s+(?<owner>\w+)$", RegexOptions.IgnoreCase)]
    private static partial Regex WordedLine();
}
