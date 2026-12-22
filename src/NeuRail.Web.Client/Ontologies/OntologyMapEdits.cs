using System.Globalization;
using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>How many of a thing one other thing may have, as the sentence builder offers it.</summary>
public enum LinkCardinality
{
    /// <summary>Each item belongs to one owner.</summary>
    One,

    /// <summary>Each item may belong to many owners.</summary>
    Many,
}

/// <summary>
/// The edits the Data Map's Simple view makes (spec §5.2, §6): each takes the document and returns a new one, so the
/// map and the text editor share one model (the editor writes the result back as YAML or JSON). They never touch a
/// <c>neurail.source</c> or <c>neurail.table</c>: where a thing lives is NeuRail's to discover.
/// </summary>
public static class OntologyMapEdits
{
    /// <summary>Finds a thing by its name, an alias, or the table it lives in (as in "call cust_mstr Customer").</summary>
    /// <param name="document">The document.</param>
    /// <param name="word">The word the user typed; a plural (<c>contracts</c>) finds its singular.</param>
    /// <returns>The thing's name, or <see langword="null"/>.</returns>
    public static string? FindThing(OntologyDocument document, string word)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(word);
        foreach (var candidate in Forms(word.Trim()))
        {
            var found = document.Classes.FirstOrDefault(pair =>
                string.Equals(pair.Key, candidate, StringComparison.OrdinalIgnoreCase)
                || pair.Value.Aliases.Contains(candidate, StringComparer.OrdinalIgnoreCase)
                || (document.ValuesOf(pair.Key) is null && pair.Value.Annotation(OntologyAnnotations.Table) is { } table
                    && (string.Equals(table, candidate, StringComparison.OrdinalIgnoreCase) || string.Equals(table.Split('.')[^1], candidate, StringComparison.OrdinalIgnoreCase))));
            if (found.Key is not null)
            {
                return found.Key;
            }
        }

        return null;
    }

    /// <summary>Whether a name can be a thing's or detail's name: a letter, then letters, digits or <c>_</c>.</summary>
    /// <param name="name">The name.</param>
    /// <returns><see langword="true"/> when it is valid.</returns>
    public static bool IsName(string? name) =>
        name is { Length: > 0 and <= OntologyLimits.MaxNameLength } && char.IsAsciiLetter(name[0]) && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    /// <summary>Renames a thing; every link, <c>is_a</c> and <c>slot_usage</c> range that named it follows.</summary>
    /// <param name="document">The document.</param>
    /// <param name="from">The thing's name.</param>
    /// <param name="to">The new name.</param>
    /// <returns>The new document.</returns>
    /// <exception cref="ArgumentException">The thing doesn't exist, or the new name is invalid or taken.</exception>
    public static OntologyDocument Rename(OntologyDocument document, string from, string to)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!document.Classes.ContainsKey(from))
        {
            throw new ArgumentException($"There's no thing named {from}.", nameof(from));
        }

        if (!IsName(to) || (document.Classes.ContainsKey(to) && !string.Equals(from, to, StringComparison.Ordinal)))
        {
            throw new ArgumentException($"{to} can't be a thing's name here: use letters, digits and _, and a name no other thing has.", nameof(to));
        }

        string? Follow(string? range) => string.Equals(range, from, StringComparison.Ordinal) ? to : range;
        var classes = document.Classes.Select(pair => new KeyValuePair<string, OntologyClass>(
            pair.Key == from ? to : pair.Key,
            pair.Value with
            {
                IsA = Follow(pair.Value.IsA),
                SlotUsage = new OntologyMap<OntologySlot>(pair.Value.SlotUsage.Select(usage => new KeyValuePair<string, OntologySlot>(usage.Key, usage.Value with { Range = Follow(usage.Value.Range) }))),
            }));
        var slots = document.Slots.Select(pair => new KeyValuePair<string, OntologySlot>(pair.Key, pair.Value with { Range = Follow(pair.Value.Range) }));
        return document with { Classes = new OntologyMap<OntologyClass>(classes), Slots = new OntologyMap<OntologySlot>(slots) };
    }

    /// <summary>Confirms a thing: it reaches queries and Chat from now on.</summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing.</param>
    /// <returns>The new document.</returns>
    public static OntologyDocument Confirm(OntologyDocument document, string thing) =>
        Change(document, thing, found => found.WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Confirmed));

    /// <summary>Sets a thing's one-line meaning.</summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing.</param>
    /// <param name="text">The meaning; empty clears it.</param>
    /// <returns>The new document.</returns>
    public static OntologyDocument Describe(OntologyDocument document, string thing, string? text) =>
        Change(document, thing, found => found with { Description = string.IsNullOrWhiteSpace(text) ? null : text.Trim() });

    /// <summary>Adds words people also use for a thing.</summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing.</param>
    /// <param name="aliases">The words.</param>
    /// <returns>The new document.</returns>
    public static OntologyDocument AddAliases(OntologyDocument document, string thing, IEnumerable<string> aliases) =>
        Change(document, thing, found => found with
        {
            Aliases = [.. found.Aliases.Concat(aliases.Select(alias => alias.Trim()).Where(alias => alias.Length > 0)).Distinct(StringComparer.OrdinalIgnoreCase)],
        });

    /// <summary>Marks a detail Confidential: Peek, previews and the trace mask its values.</summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing.</param>
    /// <param name="detail">The detail.</param>
    /// <returns>The new document.</returns>
    public static OntologyDocument MarkConfidential(OntologyDocument document, string thing, string detail)
    {
        ArgumentNullException.ThrowIfNull(document);
        var slot = document.SlotOf(thing, detail) ?? throw new ArgumentException($"{thing} has no detail named {detail}.", nameof(detail));
        var raised = slot.WithAnnotation(OntologyAnnotations.Sensitivity, "confidential");
        return document with { Slots = document.Slots.SetItem(detail, raised with { Annotations = raised.Annotations.Remove(OntologyAnnotations.SensitivityOverride) }) };
    }

    /// <summary>
    /// Lowers a Confidential detail to Internal (spec §5.5b): the label and a <c>neurail.sensitivity_override</c> with
    /// where it came from and why, so Check keeps warning (FCH7601) and saving audits it. A reason is required.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing.</param>
    /// <param name="detail">The detail.</param>
    /// <param name="reason">Why it may be shown, such as "Only test data".</param>
    /// <returns>The new document.</returns>
    /// <exception cref="ArgumentException">The reason is empty or longer than 500 characters, or the detail doesn't exist.</exception>
    public static OntologyDocument LowerSensitivity(OntologyDocument document, string thing, string detail, string reason)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500)
        {
            throw new ArgumentException("Say why it may be shown, in at most 500 characters.", nameof(reason));
        }

        var slot = document.SlotOf(thing, detail) ?? throw new ArgumentException($"{thing} has no detail named {detail}.", nameof(detail));
        var from = OntologySensitivity.Of(detail, slot).ToString().ToLowerInvariant();
        var lowered = slot.WithAnnotation(OntologyAnnotations.Sensitivity, "internal");
        lowered = lowered with
        {
            Annotations = lowered.Annotations.SetItem(
                OntologyAnnotations.SensitivityOverride,
                OntologyValue.Map(OntologyMap.Of(("from", OntologyValue.Of(from)), ("reason", OntologyValue.Of(reason.Trim()))))),
        };
        return document with { Slots = document.Slots.SetItem(detail, lowered) };
    }

    /// <summary>
    /// Draws a link: each <paramref name="item"/> belongs to one (or many) <paramref name="owner"/>, matched on one of
    /// the item's details, which becomes the link. The link is a draft until it is confirmed.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="item">The thing that holds the link, such as Invoice.</param>
    /// <param name="owner">The thing it points to, such as Customer.</param>
    /// <param name="cardinality">One or many.</param>
    /// <param name="matchOn">The item's detail that holds the owner's identifier; <see langword="null"/> to guess.</param>
    /// <returns>The new document and the link's name.</returns>
    public static (OntologyDocument Document, string Link) AddLink(OntologyDocument document, string item, string owner, LinkCardinality cardinality, string? matchOn)
    {
        ArgumentNullException.ThrowIfNull(document);
        var thing = document.Classes.Find(item) ?? throw new ArgumentException($"There's no thing named {item}.", nameof(item));
        if (!document.Classes.ContainsKey(owner))
        {
            throw new ArgumentException($"There's no thing named {owner}.", nameof(owner));
        }

        matchOn ??= GuessMatch(document, item, owner);
        var column = matchOn is null ? null : document.SlotOf(item, matchOn) is { } detail ? detail.Annotation(OntologyAnnotations.Column) ?? matchOn : null;
        var name = Unique(owner.ToLower(CultureInfo.InvariantCulture), document, matchOn);
        var link = new OntologySlot
        {
            Range = owner,
            Multivalued = cardinality == LinkCardinality.Many,
            Annotations = OntologyMap.Of<OntologyValue>((OntologyAnnotations.Status, OntologyValue.Of(OntologyAnnotations.Draft))),
        };
        if (column is not null)
        {
            link = link.WithAnnotation(OntologyAnnotations.Column, column);
        }

        var slots = thing.Slots.ToList();
        var at = matchOn is null ? -1 : slots.FindIndex(slot => string.Equals(slot, matchOn, StringComparison.Ordinal));
        if (at >= 0)
        {
            slots[at] = name;
        }
        else if (!slots.Contains(name, StringComparer.Ordinal))
        {
            slots.Add(name);
        }

        var result = document with
        {
            Classes = document.Classes.SetItem(item, thing with { Slots = slots }),
            Slots = document.Slots.SetItem(name, link),
        };

        // The detail it replaced goes when no other thing uses it.
        if (matchOn is not null && matchOn != name && !result.Classes.Values.Any(each => each.Slots.Contains(matchOn, StringComparer.Ordinal)))
        {
            result = result with { Slots = result.Slots.Remove(matchOn) };
        }

        return (result, name);
    }

    /// <summary>Confirms a link and records the share of values that matched.</summary>
    /// <param name="document">The document.</param>
    /// <param name="link">The link (slot).</param>
    /// <param name="match">The share matched, from 0 to 1, or <see langword="null"/> when unmeasured.</param>
    /// <returns>The new document.</returns>
    public static OntologyDocument ConfirmLink(OntologyDocument document, string link, double? match)
    {
        ArgumentNullException.ThrowIfNull(document);
        var slot = document.Slots.Find(link) ?? throw new ArgumentException($"There's no link named {link}.", nameof(link));
        slot = slot.WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Confirmed)
            .WithAnnotation(OntologyAnnotations.Match, match is { } share ? Math.Round(share, 2).ToString("0.##", CultureInfo.InvariantCulture) : slot.Annotation(OntologyAnnotations.Match));
        return document with { Slots = document.Slots.SetItem(link, slot) };
    }

    /// <summary>Turns a suggested link back into a plain detail (✕ on a dotted line).</summary>
    /// <param name="document">The document.</param>
    /// <param name="link">The link.</param>
    /// <returns>The new document.</returns>
    public static OntologyDocument RejectLink(OntologyDocument document, string link)
    {
        ArgumentNullException.ThrowIfNull(document);
        var slot = document.Slots.Find(link) ?? throw new ArgumentException($"There's no link named {link}.", nameof(link));
        var detail = slot with
        {
            Range = null,
            Multivalued = null,
            Annotations = slot.Annotations.Remove(OntologyAnnotations.Status).Remove(OntologyAnnotations.Match),
        };
        return document with { Slots = document.Slots.SetItem(link, detail) };
    }

    /// <summary>The links of a document: thing, link name, target, and whether confirmed.</summary>
    /// <param name="document">The document.</param>
    /// <returns>The links in thing order.</returns>
    public static IReadOnlyList<MapLink> Links(OntologyDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return
        [
            .. document.Classes.Keys.SelectMany(thing => document.SlotNamesOf(thing)
                .Select(name => (name, slot: document.SlotOf(thing, name)!))
                .Where(each => document.IsLink(each.slot))
                .Select(each => new MapLink(
                    thing,
                    each.name,
                    each.slot.Range!,
                    each.slot.Multivalued == true ? LinkCardinality.Many : LinkCardinality.One,
                    each.slot.Annotation(OntologyAnnotations.Status) is not { } status || string.Equals(status, OntologyAnnotations.Confirmed, StringComparison.OrdinalIgnoreCase),
                    double.TryParse(each.slot.Annotation(OntologyAnnotations.Match), NumberStyles.Float, CultureInfo.InvariantCulture, out var match) ? match : null)
                {
                    Title = string.IsNullOrWhiteSpace(each.slot.Title) ? null : each.slot.Title.Trim(),
                })),
        ];
    }

    // The item's detail most likely to hold the owner's key: one named after the owner or its identifier.
    private static string? GuessMatch(OntologyDocument document, string item, string owner)
    {
        var key = document.SlotNamesOf(owner).FirstOrDefault(detail => document.SlotOf(owner, detail)?.Identifier == true);
        var details = document.SlotNamesOf(item).Where(detail => !document.IsLink(document.SlotOf(item, detail)!)).ToList();
        var stem = owner.ToLower(CultureInfo.InvariantCulture);
        return details.FirstOrDefault(detail => key is not null && string.Equals(detail, key, StringComparison.OrdinalIgnoreCase) && document.SlotOf(item, detail)?.Identifier != true)
            ?? details.FirstOrDefault(detail => (detail.StartsWith(stem, StringComparison.OrdinalIgnoreCase) || detail.StartsWith(stem[..Math.Min(4, stem.Length)], StringComparison.OrdinalIgnoreCase))
                && document.SlotOf(item, detail)?.Identifier != true);
    }

    private static string Unique(string name, OntologyDocument document, string? replacing)
    {
        if (!IsName(name))
        {
            name = "link";
        }

        var candidate = name;
        for (var n = 2; document.Slots.ContainsKey(candidate) && candidate != replacing; n++)
        {
            candidate = $"{name}_{n}";
        }

        return candidate;
    }

    private static OntologyDocument Change(OntologyDocument document, string thing, Func<OntologyClass, OntologyClass> change)
    {
        ArgumentNullException.ThrowIfNull(document);
        var found = document.Classes.Find(thing) ?? throw new ArgumentException($"There's no thing named {thing}.", nameof(thing));
        return document with { Classes = document.Classes.SetItem(thing, change(found)) };
    }

    // "contracts" also tries "contract"; "addresses" also "address".
    private static IEnumerable<string> Forms(string word)
    {
        yield return word;
        if (word.EndsWith("es", StringComparison.OrdinalIgnoreCase) && word.Length > 3)
        {
            yield return word[..^2];
        }

        if (word.EndsWith('s') && word.Length > 2)
        {
            yield return word[..^1];
        }
    }
}

/// <summary>A link on the map.</summary>
/// <param name="Thing">The thing that holds it.</param>
/// <param name="Name">The link (slot) name.</param>
/// <param name="Target">The thing it points to.</param>
/// <param name="Cardinality">One or many.</param>
/// <param name="Confirmed">Whether a user confirmed it (its own status). Chat also needs both things confirmed.</param>
/// <param name="Match">The last measured share of matching values, if any.</param>
public sealed record MapLink(string Thing, string Name, string Target, LinkCardinality Cardinality, bool Confirmed, double? Match)
{
    /// <summary>What its arrow says, such as "reports to"; <see langword="null"/> when nobody worded it.</summary>
    public string? Title { get; init; }

    /// <summary>Gets the link as a sentence: "Invoice belongs to one Customer", or with its own wording, "Employee reports to one Employee".</summary>
    public string Sentence => $"{Thing} {Title ?? "belongs to"} {(Cardinality == LinkCardinality.Many ? "many" : "one")} {Target}";
}
