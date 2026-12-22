using System.Globalization;
using System.Text;
using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>How many of a thing one other thing may have, as the panel offers it.</summary>
public enum LinkCardinality
{
    /// <summary>Each item belongs to one owner.</summary>
    One,

    /// <summary>Each item may belong to many owners.</summary>
    Many,
}

/// <summary>
/// The edits the graph and its panel make (spec §6.3, §6.4): each takes the document and returns a new one, so the picture
/// and the text share one model (the editor writes the result back as YAML or JSON). An edit that can't be done throws an
/// <see cref="ArgumentException"/> whose message is a sentence for the user. A detail or link that several things list is
/// changed for the one thing only. Things are in <c>.Things.cs</c>, details in <c>.Details.cs</c>, links in <c>.Links.cs</c>.
/// </summary>
public static partial class OntologyMapEdits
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

    /// <summary>What a user typed as a name: words are joined with <c>_</c>, so "line manager" is <c>line_manager</c>.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The name; <see cref="IsName"/> says whether it is one.</returns>
    public static string NameFrom(string? text) => string.Join('_', (text ?? string.Empty).Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    /// <summary>
    /// Changes a detail or link for one thing (the one place for the shared-slot rule): the slot itself when only this thing
    /// lists it, else this thing's <c>slot_usage</c>. What <c>slot_usage</c> can't say, since it only adds to a slot and
    /// narrows it, gives the thing a copy of its own, at the same place in its list.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing.</param>
    /// <param name="slot">The detail or link.</param>
    /// <param name="change">The change, from the slot as this thing has it.</param>
    /// <returns>The new document; <see cref="Follow"/> says what the detail is called in it.</returns>
    /// <exception cref="ArgumentException">The thing has no such detail, or it comes from the thing it is a kind of and can't be changed here.</exception>
    public static OntologyDocument SetSlot(OntologyDocument document, string thing, string slot, Func<OntologySlot, OntologySlot> change)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(change);
        var definition = Thing(document, thing);
        var current = Slot(document, thing, slot);
        var wanted = change(current);
        if (wanted.Equals(current))
        {
            return document;
        }

        var lists = definition.Slots.Contains(slot, StringComparer.Ordinal);
        var shared = document.Slots.Find(slot);
        if (lists && !IsListedElsewhere(document, thing, slot))
        {
            return document with
            {
                Slots = document.Slots.SetItem(slot, wanted),
                Classes = document.Classes.SetItem(thing, definition with { SlotUsage = definition.SlotUsage.Remove(slot) }),
            };
        }

        if ((shared is null ? wanted : Narrowing(shared, wanted)) is { } usage)
        {
            usage = usage with { Extra = definition.SlotUsage.Find(slot)?.Extra ?? usage.Extra };
            var written = usage.Equals(new OntologySlot()) ? definition.SlotUsage.Remove(slot) : definition.SlotUsage.SetItem(slot, usage);
            return document with { Classes = document.Classes.SetItem(thing, definition with { SlotUsage = written }) };
        }

        return lists ? Copy(document, thing, slot, FreeSlotName(document, slot, thing, wanted), wanted) : throw Inherited(thing, slot);
    }

    /// <summary>What a thing's detail or link is called after an edit that may have renamed or copied it: the same name, or the name now at its place.</summary>
    /// <param name="before">The document before the edit.</param>
    /// <param name="after">The document after it.</param>
    /// <param name="thing">The thing, by its name in both.</param>
    /// <param name="slot">The detail's name before.</param>
    /// <returns>Its name after, or <see langword="null"/> when it is gone.</returns>
    public static string? Follow(OntologyDocument before, OntologyDocument after, string thing, string slot)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        if (after.SlotNamesOf(thing).Contains(slot, StringComparer.Ordinal))
        {
            return slot;
        }

        var (old, now) = (before.Classes.Find(thing)?.Slots ?? [], after.Classes.Find(thing)?.Slots ?? []);
        var at = old.ToList().IndexOf(slot);
        return at >= 0 && old.Count == now.Count ? now[at] : null;
    }

    private static OntologyClass Thing(OntologyDocument document, string thing) =>
        document.Classes.Find(thing) ?? throw new ArgumentException($"There's no thing named {thing}.");

    private static OntologySlot Slot(OntologyDocument document, string thing, string slot) =>
        document.SlotNamesOf(thing).Contains(slot, StringComparer.Ordinal) && document.SlotOf(thing, slot) is { } found
            ? found
            : throw new ArgumentException($"{thing} has no detail or link named {slot}.");

    private static ArgumentException Inherited(string thing, string slot) =>
        new($"{slot} comes from the thing {thing} is a kind of. Change it there.");

    private static OntologyDocument Change(OntologyDocument document, string thing, Func<OntologyClass, OntologyClass> change)
    {
        ArgumentNullException.ThrowIfNull(document);
        return document with { Classes = document.Classes.SetItem(thing, change(Thing(document, thing))) };
    }

    private static bool IsListedElsewhere(OntologyDocument document, string thing, string slot) =>
        document.Classes.Any(pair => pair.Key != thing && pair.Value.Slots.Contains(slot, StringComparer.Ordinal));

    // The slot_usage that turns the shared slot into the wanted one, or null when slot_usage can't: it can't take anything
    // away or loosen a rule. "No" is written where the shared slot says "yes" and nothing depends on the difference.
    private static OntologySlot? Narrowing(OntologySlot shared, OntologySlot wanted)
    {
        var status = wanted.Annotation(OntologyAnnotations.Status) is null && shared.Annotation(OntologyAnnotations.Status) is not null
            ? wanted.WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Confirmed)
            : wanted;
        wanted = status with { Identifier = wanted.Identifier ?? (shared.Identifier == true ? false : shared.Identifier) };
        var usage = new OntologySlot
        {
            Description = Other(shared.Description, wanted.Description),
            Title = Other(shared.Title, wanted.Title),
            Aliases = shared.Aliases.SequenceEqual(wanted.Aliases, StringComparer.Ordinal) ? [] : wanted.Aliases,
            Range = Other(shared.Range, wanted.Range),
            Identifier = shared.Identifier == wanted.Identifier ? null : wanted.Identifier,
            Required = shared.Required == wanted.Required ? null : wanted.Required,
            Multivalued = shared.Multivalued == wanted.Multivalued ? null : wanted.Multivalued,
            MinimumCardinality = shared.MinimumCardinality == wanted.MinimumCardinality ? null : wanted.MinimumCardinality,
            MaximumCardinality = shared.MaximumCardinality == wanted.MaximumCardinality ? null : wanted.MaximumCardinality,
            Pattern = Other(shared.Pattern, wanted.Pattern),
            Annotations = OntologyMap.Of(wanted.Annotations.Where(pair => shared.Annotations.Find(pair.Key)?.Equals(pair.Value) != true).Select(pair => (pair.Key, pair.Value))),
        };
        var loosens = (shared.Required == true && usage.Required == false) || (shared.Multivalued == false && usage.Multivalued == true)
            || usage.MaximumCardinality > shared.MaximumCardinality || usage.MinimumCardinality < shared.MinimumCardinality;
        return !loosens && Same(shared.Over(usage), wanted) ? usage : null;

        static string? Other(string? had, string? wants) => string.Equals(had, wants, StringComparison.Ordinal) ? null : wants;
    }

    // Whether two slots say the same, whatever the order of their annotations.
    private static bool Same(OntologySlot a, OntologySlot b) =>
        (a with { Annotations = b.Annotations }).Equals(b) && a.Annotations.Count == b.Annotations.Count
        && a.Annotations.All(pair => b.Annotations.Find(pair.Key)?.Equals(pair.Value) == true);

    // Gives a thing its own slot under a name, at the place of the one it had.
    private static OntologyDocument Copy(OntologyDocument document, string thing, string from, string to, OntologySlot slot)
    {
        var definition = document.Classes[thing];
        return document with
        {
            Slots = document.Slots.ContainsKey(to) ? document.Slots : document.Slots.SetItem(to, slot),
            Classes = document.Classes.SetItem(thing, definition with
            {
                Slots = [.. definition.Slots.Select(each => each == from ? to : each)],
                SlotUsage = definition.SlotUsage.Remove(from),
            }),
        };
    }

    // The name a slot gets, as the draft builder names them: the wanted one when it is free or an equal slot has it, else
    // the thing's name before it, else that with a number.
    private static string FreeSlotName(OntologyDocument document, string wanted, string thing, OntologySlot? slot)
    {
        var has = document.SlotNamesOf(thing);
        bool Fits(string name) => !has.Contains(name, StringComparer.OrdinalIgnoreCase)
            && (document.Slots.Find(name) is { } existing ? slot is not null && Same(existing, slot) : !document.Slots.Keys.Contains(name, StringComparer.OrdinalIgnoreCase));
        if (Fits(wanted))
        {
            return wanted;
        }

        var stem = $"{Snake(thing)}_{wanted}";
        var candidate = stem;
        for (var n = 2; !Fits(candidate); n++)
        {
            candidate = string.Create(CultureInfo.InvariantCulture, $"{stem}{n}");
        }

        return candidate;
    }

    // Drops slots that nothing lists any more, with the lists of allowed values only they used.
    private static OntologyDocument WithoutUnused(OntologyDocument document, IEnumerable<string> slots)
    {
        foreach (var name in slots.Distinct(StringComparer.Ordinal).ToList())
        {
            if (document.Slots.Find(name) is { } slot && !document.Classes.Values.Any(thing => thing.Slots.Contains(name, StringComparer.Ordinal)))
            {
                document = WithoutUnusedEnum(document with { Slots = document.Slots.Remove(name) }, slot.Range);
            }
        }

        return document;
    }

    private static OntologyDocument WithoutUnusedEnum(OntologyDocument document, string? name) =>
        name is not null && document.Enums.ContainsKey(name)
        && !document.Slots.Values.Concat(document.Classes.Values.SelectMany(thing => thing.SlotUsage.Values)).Any(slot => slot.Range == name)
            ? document with { Enums = document.Enums.Remove(name) }
            : document;

    // LineManager → line_manager.
    private static string Snake(string name)
    {
        var text = new StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]) && !char.IsUpper(name[i - 1]) && name[i - 1] != '_')
            {
                text.Append('_');
            }

            text.Append(char.ToLowerInvariant(name[i]));
        }

        return text.ToString();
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
