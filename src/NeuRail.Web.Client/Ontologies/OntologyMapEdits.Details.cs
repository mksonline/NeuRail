using NeuRail.Core.Data;
using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <content>Adding, naming, marking and removing details.</content>
public static partial class OntologyMapEdits
{
    /// <summary>Adds a plain detail to a thing.</summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing.</param>
    /// <param name="name">The detail's name.</param>
    /// <param name="column">The column it reads; <see langword="null"/> when that is its name, or there is no data.</param>
    /// <param name="range">Its kind; <see langword="null"/> for text.</param>
    /// <returns>The new document and the detail's name: shared with other things when they have an equal one, else named after the thing when the name is taken.</returns>
    /// <exception cref="ArgumentException">The name isn't one or the thing has it already, or the thing is made from a column.</exception>
    public static (OntologyDocument Document, string Detail) AddDetail(OntologyDocument document, string thing, string name, string? column = null, string? range = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        _ = Thing(document, thing);
        if (document.ValuesOf(thing) is not null)
        {
            throw new ArgumentException($"{thing} is made from a column: it is that value and nothing else.");
        }

        // A name taken from a column may hold any letter; one a user typed keeps to the usual ones.
        if (column is null)
        {
            CheckSlotName(document, thing, name, null);
        }

        var slot = new OntologySlot { Range = range };
        return Append(document, thing, name, column is null || column == name ? slot : slot.WithAnnotation(OntologyAnnotations.Column, column));
    }

    /// <summary>Removes a detail or a link from a thing, with its slot when no other thing lists it.</summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing.</param>
    /// <param name="slot">The detail or link.</param>
    /// <returns>The new document.</returns>
    public static OntologyDocument RemoveDetail(OntologyDocument document, string thing, string slot)
    {
        ArgumentNullException.ThrowIfNull(document);
        _ = Slot(document, thing, slot);
        var definition = document.Classes[thing];
        if (!definition.Slots.Contains(slot, StringComparer.Ordinal))
        {
            throw Inherited(thing, slot);
        }

        if (document.ValuesOf(thing) is not null)
        {
            throw new ArgumentException($"{slot} is what {thing} is made from. Remove {thing} instead.");
        }

        var without = document with { Classes = document.Classes.SetItem(thing, definition with { Slots = [.. definition.Slots.Where(each => each != slot)], SlotUsage = definition.SlotUsage.Remove(slot) }) };
        return WithoutUnused(without, [slot]);
    }

    /// <summary>Renames a detail or a link (its name is the far end's name) for one thing. What it reads stays the same.</summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing.</param>
    /// <param name="from">The name it has.</param>
    /// <param name="to">The new name.</param>
    /// <returns>The new document and the name: after the thing, when another thing has a different detail by that name.</returns>
    /// <exception cref="ArgumentException">The new name is empty, isn't a name, or the thing has it already.</exception>
    public static (OntologyDocument Document, string Slot) RenameSlot(OntologyDocument document, string thing, string from, string to)
    {
        ArgumentNullException.ThrowIfNull(document);
        var slot = Slot(document, thing, from);
        to = NameFrom(to);
        if (to == from)
        {
            return (document, from);
        }

        CheckSlotName(document, thing, to, from);
        if (!document.Classes[thing].Slots.Contains(from, StringComparer.Ordinal))
        {
            throw Inherited(thing, from);
        }

        // Without a column a detail reads the one it is named after, so the column is written before the name goes.
        if (document.HomeOf(thing) is not null && !(document.IsLink(slot) && IsDraft(slot)))
        {
            slot = slot.WithAnnotation(OntologyAnnotations.Column, ColumnOf(from, slot));
        }

        if (OntologySensitivity.Of(to, slot) != Sensitivity.Confidential)
        {
            slot = Labelled(from, slot);
        }

        var shared = IsListedElsewhere(document, thing, from);
        var name = FreeSlotName(shared ? document : document with { Slots = document.Slots.Remove(from), Classes = document.Classes.SetItem(thing, document.Classes[thing] with { Slots = [.. document.Classes[thing].Slots.Where(each => each != from)] }) }, to, thing, slot);
        if (shared || document.Slots.ContainsKey(name) && name != from)
        {
            return (WithoutUnused(Copy(document, thing, from, name, slot), [from]), name);
        }

        // In place, so the text keeps its order; kinds of this thing that narrow it follow.
        var slots = document.Slots.Select(pair => pair.Key == from ? new KeyValuePair<string, OntologySlot>(name, slot) : pair);
        var classes = document.Classes.Select(pair => new KeyValuePair<string, OntologyClass>(pair.Key, pair.Value with
        {
            Slots = [.. pair.Value.Slots.Select(each => each == from ? name : each)],
            SlotUsage = pair.Key == thing
                ? pair.Value.SlotUsage.Remove(from)
                : new OntologyMap<OntologySlot>(pair.Value.SlotUsage.Select(usage => usage.Key == from ? new KeyValuePair<string, OntologySlot>(name, usage.Value) : usage)),
        }));
        return (document with { Slots = new OntologyMap<OntologySlot>(slots), Classes = new OntologyMap<OntologyClass>(classes) }, name);
    }

    /// <summary>
    /// Makes a detail the one that identifies a thing; the detail that did it before stops. Links that point at the thing
    /// stay, and what was measured of them is cleared, since it was measured with the other ID.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing.</param>
    /// <param name="detail">The detail; <see langword="null"/> for none.</param>
    /// <returns>The new document.</returns>
    /// <exception cref="ArgumentException">It is a link, or the thing is made from a column.</exception>
    public static OntologyDocument SetIdentifier(OntologyDocument document, string thing, string? detail)
    {
        ArgumentNullException.ThrowIfNull(document);
        _ = Thing(document, thing);
        if (document.ValuesOf(thing) is not null)
        {
            throw new ArgumentException($"{thing} is made from a column: that value is its ID.");
        }

        if (detail is not null && document.IsLink(Slot(document, thing, detail)))
        {
            throw new ArgumentException($"{detail} is a link, so it can't be the ID.");
        }

        foreach (var other in document.SlotNamesOf(thing).Where(name => name != detail && document.SlotOf(thing, name)?.Identifier == true).ToList())
        {
            document = SetSlot(document, thing, other, slot => slot with { Identifier = null });
        }

        if (detail is not null)
        {
            document = SetSlot(document, thing, detail, slot => slot with { Identifier = true, Multivalued = null });
        }

        // Straight in both places a match can be written, since every link to the thing is meant.
        OntologySlot Unmeasured(OntologySlot slot) => slot with { Annotations = slot.Annotations.Remove(OntologyAnnotations.Match) };
        var links = Links(document).Where(link => link.Target == thing).Select(link => (link.Thing, link.Name)).ToHashSet();
        var names = links.Select(link => link.Name).ToHashSet(StringComparer.Ordinal);
        return document with
        {
            Slots = new OntologyMap<OntologySlot>(document.Slots.Select(pair => new KeyValuePair<string, OntologySlot>(pair.Key, names.Contains(pair.Key) && pair.Value.Range == thing ? Unmeasured(pair.Value) : pair.Value))),
            Classes = new OntologyMap<OntologyClass>(document.Classes.Select(pair => new KeyValuePair<string, OntologyClass>(pair.Key, pair.Value with
            {
                SlotUsage = new OntologyMap<OntologySlot>(pair.Value.SlotUsage.Select(usage => new KeyValuePair<string, OntologySlot>(usage.Key, links.Contains((pair.Key, usage.Key)) ? Unmeasured(usage.Value) : usage.Value))),
            }))),
        };
    }

    /// <summary>Says whether Chat may use a detail: one it may not is a draft.</summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing.</param>
    /// <param name="slot">The detail.</param>
    /// <param name="usable">Whether Chat may use it, once its thing is confirmed.</param>
    /// <returns>The new document.</returns>
    public static OntologyDocument SetUsable(OntologyDocument document, string thing, string slot, bool usable) =>
        SetSlot(document, thing, slot, found => found.WithAnnotation(OntologyAnnotations.Status, usable ? null : OntologyAnnotations.Draft));

    /// <summary>Gives a detail the list of values it may hold, or takes the list away.</summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing.</param>
    /// <param name="detail">The detail.</param>
    /// <param name="values">The values; none for any value.</param>
    /// <returns>The new document.</returns>
    public static OntologyDocument SetAllowedValues(OntologyDocument document, string thing, string detail, IReadOnlyList<string>? values)
    {
        ArgumentNullException.ThrowIfNull(document);
        var slot = Slot(document, thing, detail);
        var had = slot.Range is { } range ? document.Enums.Find(range) : null;
        var kept = Words(values ?? []);
        if (kept.Count == 0)
        {
            return had is null ? document : WithoutUnusedEnum(SetSlot(document, thing, detail, found => found with { Range = null }), slot.Range);
        }

        // Its own list is changed in place; one that others use too is left as it is.
        var alone = had is not null && UsersOf(document, slot.Range!).Count() == 1;
        var name = alone ? slot.Range! : FreeThingName(document, $"{detail}_values");
        var list = new OntologyEnum
        {
            Description = had?.Description,
            PermissibleValues = OntologyMap.Of(kept.Select(value => (value, had?.PermissibleValues.Find(value) ?? new OntologyPermissibleValue()))),
            Extra = had?.Extra ?? OntologyMap<OntologyValue>.Empty,
        };
        return SetSlot(document with { Enums = document.Enums.SetItem(name, list) }, thing, detail, found => found with { Range = name });
    }

    /// <summary>Marks a detail Confidential: Peek, previews and the trace mask its values.</summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing.</param>
    /// <param name="detail">The detail.</param>
    /// <returns>The new document.</returns>
    public static OntologyDocument MarkConfidential(OntologyDocument document, string thing, string detail)
    {
        ArgumentNullException.ThrowIfNull(document);
        return SetSlot(document, thing, detail, slot =>
        {
            var raised = slot.WithAnnotation(OntologyAnnotations.Sensitivity, "confidential");
            return raised with { Annotations = raised.Annotations.Remove(OntologyAnnotations.SensitivityOverride) };
        });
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

        var slot = Slot(document, thing, detail);
        var from = OntologySensitivity.Of(detail, slot).ToString().ToLowerInvariant();
        var lowered = slot.WithAnnotation(OntologyAnnotations.Sensitivity, "internal");
        lowered = lowered with
        {
            Annotations = lowered.Annotations.SetItem(
                OntologyAnnotations.SensitivityOverride,
                OntologyValue.Map(OntologyMap.Of(("from", OntologyValue.Of(from)), ("reason", OntologyValue.Of(reason.Trim()))))),
        };
        return SetSlot(document, thing, detail, _ => lowered);
    }

    /// <summary>The column a detail or link reads: the one it names, else the one it is named after.</summary>
    /// <param name="name">The detail's name.</param>
    /// <param name="slot">The detail.</param>
    /// <returns>The column.</returns>
    internal static string ColumnOf(string name, OntologySlot slot) => slot.Annotation(OntologyAnnotations.Column) ?? name;

    // The detail of a thing, no link, that reads a column.
    private static string? DetailReading(OntologyDocument document, string thing, string column) =>
        document.SlotNamesOf(thing).FirstOrDefault(name => document.SlotOf(thing, name) is { } slot && !document.IsLink(slot) && string.Equals(ColumnOf(name, slot), column, StringComparison.OrdinalIgnoreCase));

    // Adds a slot at the end of a thing's list.
    private static (OntologyDocument Document, string Slot) Append(OntologyDocument document, string thing, string wanted, OntologySlot slot)
    {
        var name = FreeSlotName(document, wanted, thing, slot);
        var definition = document.Classes[thing];
        return (document with
        {
            Slots = document.Slots.ContainsKey(name) ? document.Slots : document.Slots.SetItem(name, slot),
            Classes = document.Classes.SetItem(thing, definition with { Slots = [.. definition.Slots, name] }),
        }, name);
    }

    private static void CheckSlotName(OntologyDocument document, string thing, string? name, string? own)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Give it a name.");
        }

        if (!IsName(name))
        {
            throw new ArgumentException($"{name} can't be a name here: start with a letter, then use letters, digits and _.");
        }

        if (document.SlotNamesOf(thing).Any(other => other != own && string.Equals(other, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException($"{thing} has a detail or link named {name} already.");
        }
    }

    // A detail can count as confidential by its name alone; before that name goes, the label is written down.
    private static OntologySlot Labelled(string name, OntologySlot slot) =>
        OntologySensitivity.Of(name, slot) == Sensitivity.Confidential && OntologySensitivity.Of("detail", slot) != Sensitivity.Confidential
            ? slot.WithAnnotation(OntologyAnnotations.Sensitivity, "confidential")
            : slot;

    // How sensitive a detail is, with why it was lowered: it follows the values wherever they go.
    private static OntologyMap<OntologyValue> Labels(string name, OntologySlot slot) =>
        OntologyMap.Of(Labelled(name, slot).Annotations.Where(pair => pair.Key is OntologyAnnotations.Sensitivity or OntologyAnnotations.SensitivityOverride).Select(pair => (pair.Key, pair.Value)));

    private static IEnumerable<(string Thing, string Slot)> UsersOf(OntologyDocument document, string range) =>
        document.Classes.Keys.SelectMany(thing => document.SlotNamesOf(thing).Where(slot => document.SlotOf(thing, slot)?.Range == range).Select(slot => (thing, slot)));
}
