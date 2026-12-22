using System.Globalization;
using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <content>Drawing, matching, confirming and turning back links.</content>
public static partial class OntologyMapEdits
{
    /// <summary>
    /// Draws a link: each <paramref name="item"/> belongs to one (or many) <paramref name="owner"/>, matched on one of
    /// the item's details, which becomes the link. The link is a draft until it is confirmed.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="item">The thing that holds the value, such as Invoice.</param>
    /// <param name="owner">The thing it points to, such as Customer; it may be the same thing, as for "reports to".</param>
    /// <param name="cardinality">One or many.</param>
    /// <param name="matchOn">The item's detail that holds the owner's identifier; <see langword="null"/> to guess.</param>
    /// <returns>The new document and the link's name.</returns>
    /// <exception cref="ArgumentException">A thing is missing, the item is made from a column, or the detail can't hold the value.</exception>
    public static (OntologyDocument Document, string Link) AddLink(OntologyDocument document, string item, string owner, LinkCardinality cardinality, string? matchOn)
    {
        ArgumentNullException.ThrowIfNull(document);
        _ = Thing(document, item);
        _ = Thing(document, owner);
        if (document.ValuesOf(item) is not null)
        {
            throw new ArgumentException($"{item} is made from a column, so it can't hold a link. Draw it from the other thing.");
        }

        matchOn ??= GuessMatch(document, item, owner);
        var column = matchOn is not null ? CheckMatch(document, item, owner, matchOn) : MadeFromColumn(document, item, owner);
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

        var name = Unique(item == owner ? SelfLinkName(matchOn, owner) : owner.ToLower(CultureInfo.InvariantCulture), document, item, matchOn);
        return (Taking(document, item, name, link, matchOn), name);
    }

    /// <summary>The detail most likely to hold a thing's identifier: one named after the thing or its identifier, or, for a thing made from a column, the one that reads it.</summary>
    /// <param name="document">The document.</param>
    /// <param name="item">The thing whose detail it is.</param>
    /// <param name="owner">The thing whose identifier it holds.</param>
    /// <returns>The detail, or <see langword="null"/>.</returns>
    public static string? GuessMatch(OntologyDocument document, string item, string owner)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(owner);
        if (document.ValuesOf(owner) is not null)
        {
            return MadeFromColumn(document, item, owner) is { } column ? DetailReading(document, item, column) : null;
        }

        if (item == owner)
        {
            // Nothing in the names says which one points back at its own table.
            return null;
        }

        var key = document.SlotNamesOf(owner).FirstOrDefault(detail => document.SlotOf(owner, detail)?.Identifier == true);
        var details = MatchChoices(document, item, null).Where(detail => document.SlotOf(item, detail)!.Identifier != true).ToList();
        var stem = owner.ToLower(CultureInfo.InvariantCulture);
        return details.FirstOrDefault(detail => key is not null && string.Equals(detail, key, StringComparison.OrdinalIgnoreCase))
            ?? details.FirstOrDefault(detail => detail.StartsWith(stem, StringComparison.OrdinalIgnoreCase) || detail.StartsWith(stem[..Math.Min(4, stem.Length)], StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The details a link can match on: those that aren't links, and for a link to the same thing, not the ID.</summary>
    /// <param name="document">The document.</param>
    /// <param name="item">The thing that holds the value.</param>
    /// <param name="owner">The thing the link points to; <see langword="null"/> when it isn't chosen yet.</param>
    /// <returns>The details' names.</returns>
    public static IReadOnlyList<string> MatchChoices(OntologyDocument document, string? item, string? owner)
    {
        ArgumentNullException.ThrowIfNull(document);
        return item is null ? [] : [.. document.SlotNamesOf(item).Where(name => document.SlotOf(item, name) is { } slot && !document.IsLink(slot) && !(item == owner && slot.Identifier == true))];
    }

    /// <summary>
    /// Matches a link on another detail: the link reads that detail's column and takes its place, so no column is read
    /// twice. What was measured is cleared. The column the link read before is read by nothing now.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing that holds the link.</param>
    /// <param name="link">The link.</param>
    /// <param name="detail">The detail; <see langword="null"/> for nothing to match on.</param>
    /// <returns>The new document.</returns>
    /// <exception cref="ArgumentException">The detail is a link, or the ID of the thing the link leads back to.</exception>
    public static OntologyDocument MatchOn(OntologyDocument document, string thing, string link, string? detail)
    {
        ArgumentNullException.ThrowIfNull(document);
        var slot = Slot(document, thing, link);
        if (detail is null)
        {
            // Without a column a confirmed link would read the one it is named after, so it is a draft again.
            return SetSlot(document, thing, link, found => found with
            {
                Annotations = found.WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Draft).Annotations.Remove(OntologyAnnotations.Column).Remove(OntologyAnnotations.Match),
            });
        }

        var column = CheckMatch(document, thing, slot.Range!, detail);
        var matched = slot.WithAnnotation(OntologyAnnotations.Column, column);
        matched = matched with { Annotations = matched.Annotations.Remove(OntologyAnnotations.Match).Remove(OntologyAnnotations.Sensitivity).Remove(OntologyAnnotations.SensitivityOverride) };
        var moved = SetSlot(document, thing, link, _ => matched);
        return Taking(moved, thing, Follow(document, moved, thing, link)!, null, detail);
    }

    /// <summary>
    /// Turns a link round: the other thing holds the value. The link becomes a draft matched on what NeuRail finds there, and
    /// the column it read is a plain detail again.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing that holds the link now.</param>
    /// <param name="link">The link.</param>
    /// <returns>The new document, the thing that holds the link and the link's name.</returns>
    /// <exception cref="ArgumentException">The link leads back to its own thing, or the other thing is made from a column.</exception>
    public static (OntologyDocument Document, string Thing, string Link) SwapLink(OntologyDocument document, string thing, string link)
    {
        ArgumentNullException.ThrowIfNull(document);
        var slot = Slot(document, thing, link);
        var other = slot.Range!;
        if (other == thing)
        {
            throw new ArgumentException($"The link leads back to {thing}, so there is no other way round.");
        }

        if (document.ValuesOf(other) is not null)
        {
            throw new ArgumentException($"{other} is made from a column of {thing}, so {thing} holds the value.");
        }

        document = slot.Annotation(OntologyAnnotations.Column) is null ? RemoveDetail(document, thing, link) : RejectLink(document, thing, link);
        var (turned, name) = AddLink(document, other, thing, slot.Multivalued == true ? LinkCardinality.Many : LinkCardinality.One, null);
        return (SetSlot(turned, other, name, found => found with { Title = slot.Title, Aliases = slot.Aliases, Description = slot.Description }), other, name);
    }

    /// <summary>Confirms a link for one thing and records the share of values that matched.</summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing that holds the link.</param>
    /// <param name="link">The link (slot).</param>
    /// <param name="match">The share matched, from 0 to 1, or <see langword="null"/> when unmeasured.</param>
    /// <returns>The new document.</returns>
    public static OntologyDocument ConfirmLink(OntologyDocument document, string thing, string link, double? match) =>
        SetSlot(document, thing, link, slot => Measured(slot, match).WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Confirmed));

    /// <summary>Records how well a link matched on real data.</summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing that holds the link.</param>
    /// <param name="link">The link.</param>
    /// <param name="match">The share matched, from 0 to 1.</param>
    /// <returns>The new document.</returns>
    public static OntologyDocument RecordMatch(OntologyDocument document, string thing, string link, double match) =>
        SetSlot(document, thing, link, slot => Measured(slot, match));

    /// <summary>Turns a link back into a plain detail that reads the same column. A draft that is matched on nothing reads no column, so it goes.</summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing that holds the link.</param>
    /// <param name="link">The link.</param>
    /// <returns>The new document.</returns>
    public static OntologyDocument RejectLink(OntologyDocument document, string thing, string link) =>
        MatchColumn(document, thing, link) is null && document.Classes[thing].Slots.Contains(link, StringComparer.Ordinal)
            ? RemoveDetail(document, thing, link)
            : SetSlot(document, thing, link, Plain);

    /// <summary>Why a link can't be confirmed yet.</summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing that holds the link.</param>
    /// <param name="link">The link.</param>
    /// <returns>The reason, as a sentence; <see langword="null"/> when it can.</returns>
    public static string? WhyNotConfirm(OntologyDocument document, string thing, string link)
    {
        ArgumentNullException.ThrowIfNull(document);
        var slot = Slot(document, thing, link);
        var target = slot.Range!;
        return new[] { thing, target }.FirstOrDefault(end => document.HomeOf(end) is null) is { } empty ? $"{empty} has no data yet, so there is nothing to match."
            : MatchColumn(document, thing, link) is null ? $"Say which detail of {thing} it is matched on."
            : !document.SlotNamesOf(target).Any(name => document.SlotOf(target, name)?.Identifier == true) ? $"{target} has no ID, so nothing says which {target} a value means."
            : null;
    }

    /// <summary>The column a link is matched on: the one it names. A link the user wrote without one reads the column it is named after; a draft without one has nothing to match on yet.</summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing that holds the link.</param>
    /// <param name="link">The link.</param>
    /// <returns>The column, or <see langword="null"/>.</returns>
    public static string? MatchColumn(OntologyDocument document, string thing, string link)
    {
        ArgumentNullException.ThrowIfNull(document);
        var slot = Slot(document, thing, link);
        return slot.Annotation(OntologyAnnotations.Column) ?? (IsDraft(slot) ? null : link);
    }

    /// <summary>Confirms every draft thing, and every draft link that can be confirmed.</summary>
    /// <param name="document">The document.</param>
    /// <returns>The new document; the same one when nothing is a draft or no draft can be confirmed.</returns>
    public static OntologyDocument ConfirmAll(OntologyDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        foreach (var thing in document.Classes.Where(pair => !pair.Value.IsConfirmed).Select(pair => pair.Key).ToList())
        {
            document = Confirm(document, thing);
        }

        foreach (var link in Links(document).Where(link => !link.Confirmed))
        {
            if (WhyNotConfirm(document, link.Thing, link.Name) is null)
            {
                document = ConfirmLink(document, link.Thing, link.Name, null);
            }
        }

        return document;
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

    // The column of the item that the owner is made from, if it is made from one of them.
    private static string? MadeFromColumn(OntologyDocument document, string item, string owner) =>
        document.HomeOf(owner) is { Column: { } column } home && document.HomeOf(item) is { } own && home.Equals(own with { Column = column }) ? column : null;

    // What a detail that a link is matched on must be, and the column it reads.
    private static string CheckMatch(OntologyDocument document, string item, string owner, string detail)
    {
        var slot = Slot(document, item, detail);
        return document.IsLink(slot) ? throw new ArgumentException($"{detail} is a link already.")
            : item == owner && slot.Identifier == true ? throw new ArgumentException($"{detail} is the ID of {item}: a link on it would lead every {item} to itself.")
            : ColumnOf(detail, slot);
    }

    // Puts a link where the detail it is matched on was; that detail goes, since the link reads its column. The ID stays: it
    // identifies the thing whatever else it matches. The link keeps how sensitive the values are, and that there must be one.
    private static OntologyDocument Taking(OntologyDocument document, string thing, string name, OntologySlot? link, string? detail)
    {
        var definition = document.Classes[thing];
        var replaced = detail is not null && definition.Slots.Contains(detail, StringComparer.Ordinal) && document.SlotOf(thing, detail) is { Identifier: not true } plain ? plain : null;
        if (replaced is not null)
        {
            var labels = Labels(detail!, replaced);
            OntologySlot Inherit(OntologySlot slot) => slot with
            {
                Required = slot.Required ?? replaced.Required,
                Annotations = labels.Aggregate(slot.Annotations, (all, label) => all.SetItem(label.Key, label.Value)),
            };
            if (link is not null)
            {
                link = Inherit(link);
            }
            else
            {
                document = SetSlot(document, thing, name, Inherit);
                definition = document.Classes[thing];
            }
        }

        var slots = definition.Slots.Where(slot => slot != name || slot == detail).ToList();
        var at = replaced is null ? -1 : slots.IndexOf(detail!);
        if (at >= 0)
        {
            slots[at] = name;
        }
        else
        {
            at = definition.Slots.ToList().IndexOf(name);
            slots.Insert(at >= 0 ? at : slots.Count, name);
        }

        var result = document with
        {
            Classes = document.Classes.SetItem(thing, definition with { Slots = slots, SlotUsage = replaced is null ? definition.SlotUsage : definition.SlotUsage.Remove(detail!) }),
            Slots = link is null ? document.Slots : document.Slots.SetItem(name, link),
        };
        return replaced is null ? result : WithoutUnused(result, [detail!]);
    }

    private static bool IsDraft(OntologySlot slot) => string.Equals(slot.Annotation(OntologyAnnotations.Status), OntologyAnnotations.Draft, StringComparison.OrdinalIgnoreCase);

    private static OntologySlot Measured(OntologySlot slot, double? match) =>
        match is { } share ? slot.WithAnnotation(OntologyAnnotations.Match, Math.Round(share, 2).ToString("0.##", CultureInfo.InvariantCulture)) : slot;

    // A link without what makes it one.
    private static OntologySlot Plain(OntologySlot link) => link with
    {
        Range = null,
        Multivalued = null,
        Annotations = link.Annotations.Remove(OntologyAnnotations.Status).Remove(OntologyAnnotations.Match),
    };

    // MgrID, mgr_id → mgr: a link to the same thing is named after its column, since the thing's name says nothing.
    private static string SelfLinkName(string? matchOn, string owner)
    {
        var name = Snake(matchOn ?? string.Empty);
        name = (name.EndsWith("_id", StringComparison.Ordinal) ? name[..^3] : name).TrimEnd('_');
        return name.Length == 0 || name == "id" ? Snake(owner) : name;
    }

    // A free name for a link; the detail it replaces may give its own, unless another thing uses that too.
    private static string Unique(string name, OntologyDocument document, string item, string? replacing)
    {
        if (!IsName(name))
        {
            name = "link";
        }

        var free = replacing is not null && !IsListedElsewhere(document, item, replacing) && document.SlotOf(item, replacing)?.Identifier != true ? replacing : null;
        var candidate = name;
        for (var n = 2; document.Slots.Keys.Any(slot => slot != free && string.Equals(slot, candidate, StringComparison.OrdinalIgnoreCase)); n++)
        {
            candidate = $"{name}_{n}";
        }

        return candidate;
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
