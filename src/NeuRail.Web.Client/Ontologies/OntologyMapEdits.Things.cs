using System.Globalization;
using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <content>Adding, naming, confirming and removing things.</content>
public static partial class OntologyMapEdits
{
    /// <summary>Renames a thing; every link, <c>is_a</c> and <c>slot_usage</c> range that named it follows.</summary>
    /// <param name="document">The document.</param>
    /// <param name="from">The thing's name.</param>
    /// <param name="to">The new name.</param>
    /// <returns>The new document.</returns>
    /// <exception cref="ArgumentException">The thing doesn't exist, or the new name is invalid or taken.</exception>
    public static OntologyDocument Rename(OntologyDocument document, string from, string to)
    {
        ArgumentNullException.ThrowIfNull(document);
        _ = Thing(document, from);
        CheckThingName(document, to, from);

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

    /// <summary>Replaces the other words people use for a thing.</summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing.</param>
    /// <param name="aliases">The words; none clears them.</param>
    /// <returns>The new document.</returns>
    public static OntologyDocument SetAliases(OntologyDocument document, string thing, IEnumerable<string> aliases) =>
        Change(document, thing, found => found with { Aliases = Words(aliases) });

    /// <summary>Adds a draft thing with no data behind it.</summary>
    /// <param name="document">The document.</param>
    /// <param name="name">Its name; <see langword="null"/> for "Thing", "Thing2" and so on.</param>
    /// <returns>The new document and the thing's name.</returns>
    /// <exception cref="ArgumentException">The name isn't one, or is taken.</exception>
    public static (OntologyDocument Document, string Thing) AddBlankThing(OntologyDocument document, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        name = name is null ? FreeThingName(document, "Thing") : NameFrom(name);
        CheckThingName(document, name, null);
        return (document with { Classes = document.Classes.SetItem(name, new OntologyClass().WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Draft)) }, name);
    }

    /// <summary>
    /// Copies things from NeuRail's guess, as drafts. A link the source declares comes as a draft link when its other end is
    /// on the map, whichever of the two is added last; until then its column is a plain detail.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="suggested">NeuRail's guess.</param>
    /// <param name="names">The things to copy, by their names in the guess; one that is on the map already is left out.</param>
    /// <returns>The new document.</returns>
    public static OntologyDocument AddSuggested(OntologyDocument document, OntologyDocument suggested, IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(suggested);
        ArgumentNullException.ThrowIfNull(names);

        // What each suggested thing is called on the map: by where it lives, since the user may have renamed it.
        var homes = document.Classes.Keys.Where(name => document.HomeOf(name) is not null).GroupBy(name => document.HomeOf(name)!.Value).ToDictionary(group => group.Key, group => group.First());
        var onMap = suggested.Classes.Keys.Where(name => suggested.HomeOf(name) is { } home && homes.ContainsKey(home)).ToDictionary(name => name, name => homes[suggested.HomeOf(name)!.Value], StringComparer.Ordinal);
        var added = names.Where(name => suggested.Classes.ContainsKey(name) && !onMap.ContainsKey(name)).Distinct(StringComparer.Ordinal).ToList();
        foreach (var name in added)
        {
            var own = FreeThingName(document, name);
            onMap[name] = own;
            document = document with { Classes = document.Classes.SetItem(own, suggested.Classes[name] with { Slots = [], SlotUsage = OntologyMap<OntologySlot>.Empty, IsA = null }) };
        }

        foreach (var name in added)
        {
            foreach (var slotName in suggested.SlotNamesOf(name))
            {
                if (suggested.SlotOf(name, slotName) is { } slot)
                {
                    slot = !suggested.IsLink(slot) ? slot : onMap.TryGetValue(slot.Range!, out var target) ? slot with { Range = target } : Plain(slot);
                    document = Append(document, onMap[name], slotName, slot).Document;
                }
            }
        }

        // The other way round: a thing already on the map whose column was a plain detail while the new thing was missing.
        foreach (var (name, own) in onMap.Where(pair => !added.Contains(pair.Key)))
        {
            foreach (var slotName in suggested.SlotNamesOf(name))
            {
                if (suggested.SlotOf(name, slotName) is { Range: { } range } link && added.Contains(range)
                    && DetailReading(document, own, OntologyNames.ColumnOf(slotName, link)) is { } detail && document.SlotOf(own, detail)!.Identifier != true)
                {
                    document = SetSlot(document, own, detail, plain => plain with
                    {
                        Range = onMap[range],
                        Annotations = plain.WithAnnotation(OntologyAnnotations.Column, OntologyNames.ColumnOf(slotName, link)).WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Draft).Annotations,
                    });
                }
            }
        }

        return document;
    }

    /// <summary>
    /// Makes a thing of a column (spec §5.5): one of it per different value. The detail that held the value becomes a link
    /// to it, as confirmed as the thing it is on, since it always matches.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing whose column it is.</param>
    /// <param name="detail">The detail that reads the column.</param>
    /// <param name="name">The new thing's name; <see langword="null"/> to name it after the detail.</param>
    /// <returns>The new document, the new thing and the link.</returns>
    /// <exception cref="ArgumentException">The detail is the ID or a link, the thing has no data, or the name can't be used.</exception>
    public static (OntologyDocument Document, string Thing, string Link) AddColumnThing(OntologyDocument document, string thing, string detail, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var parent = Thing(document, thing);
        var slot = Slot(document, thing, detail);
        if (WhyNotAThing(document, thing, detail) is { } reason)
        {
            throw new ArgumentException(reason);
        }

        var column = OntologyNames.ColumnOf(detail, slot);
        name = string.IsNullOrWhiteSpace(name) ? FreeThingName(document, Pascal(detail)) : NameFrom(name);
        CheckThingName(document, name, null);
        var status = parent.IsConfirmed ? OntologyAnnotations.Confirmed : OntologyAnnotations.Draft;
        var made = new OntologyClass
        {
            Annotations = OntologyMap.Of(
                (OntologyAnnotations.Source, parent.Annotations[OntologyAnnotations.Source]),
                (OntologyAnnotations.Table, parent.Annotations[OntologyAnnotations.Table]),
                (OntologyAnnotations.ValuesOf, OntologyValue.Of(column)),
                (OntologyAnnotations.Status, OntologyValue.Of(status))),
        };
        document = document with { Classes = document.Classes.SetItem(name, made) };

        // The value itself keeps its kind, its rules and its label; the link keeps what is about the relation.
        var id = new OntologySlot { Identifier = true, Range = slot.Range, Pattern = slot.Pattern, Annotations = Labels(detail, slot) }.WithAnnotation(OntologyAnnotations.Column, column);
        document = Append(document, name, $"{detail}_name", id).Document;
        var linked = SetSlot(document, thing, detail, was => (was with { Range = name, Pattern = null })
            .WithAnnotation(OntologyAnnotations.Column, column).WithAnnotation(OntologyAnnotations.Status, status));
        return (linked, name, Follow(document, linked, thing, detail)!);
    }

    /// <summary>Why a detail can't become a thing of its own.</summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing whose detail it is.</param>
    /// <param name="detail">The detail.</param>
    /// <returns>The reason, as a sentence; <see langword="null"/> when it can.</returns>
    public static string? WhyNotAThing(OntologyDocument document, string thing, string detail)
    {
        ArgumentNullException.ThrowIfNull(document);
        var slot = Slot(document, thing, detail);
        return document.IsLink(slot) ? $"{detail} is a link already."
            : slot.Identifier == true ? $"{detail} is the ID of {thing}: every value is one {thing} already."
            : document.ValuesOf(thing) is not null ? $"{thing} is made from a column itself."
            : document.HomeOf(thing) is not { } home ? $"{thing} has no data yet, so {detail} has no values to make a thing of."
            : document.Classes.Keys.FirstOrDefault(name => document.HomeOf(name)?.Equals(home with { Column = OntologyNames.ColumnOf(detail, slot) }) == true) is { } made ? $"{made} is made from that column already."
            : null;
    }

    /// <summary>
    /// Removes a thing. Links that pointed at it become plain details (a draft matched on nothing goes), and things made from its columns go with it
    /// (<see cref="MadeFrom"/>). The data it was read from isn't touched.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing.</param>
    /// <returns>The new document.</returns>
    public static OntologyDocument RemoveThing(OntologyDocument document, string thing)
    {
        ArgumentNullException.ThrowIfNull(document);
        _ = Thing(document, thing);
        var gone = MadeFrom(document, thing).Append(thing).ToList();
        foreach (var link in Links(document).Where(link => gone.Contains(link.Target) && !gone.Contains(link.Thing)))
        {
            // One that comes from a parent is turned back there, where it is listed.
            if (document.Classes[link.Thing].Slots.Contains(link.Name, StringComparer.Ordinal))
            {
                document = RejectLink(document, link.Thing, link.Name);
            }
        }

        var slots = gone.SelectMany(name => document.Classes[name].Slots).ToList();
        foreach (var name in gone)
        {
            document = document with { Classes = document.Classes.Remove(name) };
        }

        foreach (var (name, orphan) in document.Classes.Where(pair => pair.Value.IsA is { } parent && gone.Contains(parent)).ToList())
        {
            document = document with { Classes = document.Classes.SetItem(name, orphan with { IsA = null }) };
        }

        return WithoutUnused(document, slots);
    }

    /// <summary>The things made from a thing's columns: they go when it goes.</summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing.</param>
    /// <returns>Their names; none for a thing made from a column, or when another thing has the same rows.</returns>
    public static IReadOnlyList<string> MadeFrom(OntologyDocument document, string thing)
    {
        ArgumentNullException.ThrowIfNull(document);
        return document.HomeOf(thing) is not { Column: null } home || document.Classes.Keys.Any(other => other != thing && document.HomeOf(other)?.Equals(home) == true)
            ? []
            : [.. document.Classes.Keys.Where(other => document.HomeOf(other) is { Column: not null } made && (made with { Column = null }).Equals(home))];
    }

    /// <summary>Gives a thing that has no data its table.</summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing.</param>
    /// <param name="source">The source, as <c>neurail.source</c> names it.</param>
    /// <param name="table">The table, file or sheet.</param>
    /// <returns>The new document.</returns>
    /// <exception cref="ArgumentException">The thing has data already.</exception>
    public static OntologyDocument TieToData(OntologyDocument document, string thing, string source, string table)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(table);
        return Change(document, thing, found => found.Annotation(OntologyAnnotations.Source) is null
            ? found.WithAnnotation(OntologyAnnotations.Source, source).WithAnnotation(OntologyAnnotations.Table, table)
            : throw new ArgumentException($"{thing} has data already."));
    }

    private static void CheckThingName(OntologyDocument document, string? name, string? own)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Give it a name.");
        }

        if (!IsName(name) || document.Classes.Keys.Concat(document.Types.Keys).Concat(document.Enums.Keys).Any(other => other != own && string.Equals(other, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException($"{name} can't be a thing's name here: use letters, digits and _, and a name no other thing has.");
        }
    }

    private static string FreeThingName(OntologyDocument document, string wanted)
    {
        var taken = document.Classes.Keys.Concat(document.Types.Keys).Concat(document.Enums.Keys).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var candidate = wanted;
        for (var n = 2; taken.Contains(candidate); n++)
        {
            candidate = string.Create(CultureInfo.InvariantCulture, $"{wanted}{n}");
        }

        return candidate;
    }

    /// <summary>The words of a list people typed: without spaces around them, empty ones or repeats.</summary>
    /// <param name="words">What was typed.</param>
    /// <returns>The words.</returns>
    internal static List<string> Words(IEnumerable<string> words) =>
        [.. words.Select(word => word.Trim()).Where(word => word.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];

    // job_title → JobTitle. A name that can't start a thing's name gets one that can.
    private static string Pascal(string detail)
    {
        var name = string.Concat(detail.Split(['_', ' ', '-'], StringSplitOptions.RemoveEmptyEntries).Select(word => char.ToUpperInvariant(word[0]) + word[1..]));
        name = new string([.. name.Where(char.IsAsciiLetterOrDigit)]);
        return IsName(name) ? name : "Thing";
    }
}
