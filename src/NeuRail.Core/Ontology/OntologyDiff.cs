namespace NeuRail.Core.Ontology;

/// <summary>How much of an ontology a reset touches (spec §5.3).</summary>
public enum OntologyScopeKind
{
    /// <summary>One detail: its slot, and its thing's narrowing of it.</summary>
    Detail,

    /// <summary>One thing: its description, aliases, annotations, details and links; links the user added are kept.</summary>
    Thing,

    /// <summary>One link (a slot whose range is a class).</summary>
    Link,

    /// <summary>Every thing NeuRail found in one source.</summary>
    Source,

    /// <summary>The whole ontology.</summary>
    Whole,
}

/// <summary>A part of an ontology to compare or reset.</summary>
/// <param name="Kind">How much it covers.</param>
/// <param name="Name">The thing (<see cref="OntologyScopeKind.Thing"/>), slot (detail or link) or source; none for the whole.</param>
/// <param name="Thing">For a detail, the thing it belongs to; <see langword="null"/> for the slot alone.</param>
public sealed record OntologyScope(OntologyScopeKind Kind, string? Name = null, string? Thing = null)
{
    /// <summary>The whole ontology.</summary>
    public static OntologyScope Whole { get; } = new(OntologyScopeKind.Whole);

    /// <summary>One detail of a thing.</summary>
    /// <param name="thing">The thing's name.</param>
    /// <param name="slot">The detail's slot name.</param>
    /// <returns>The scope.</returns>
    public static OntologyScope Detail(string? thing, string slot) => new(OntologyScopeKind.Detail, slot, thing);

    /// <summary>One thing.</summary>
    /// <param name="name">The thing's name.</param>
    /// <returns>The scope.</returns>
    public static OntologyScope ForThing(string name) => new(OntologyScopeKind.Thing, name);

    /// <summary>One link.</summary>
    /// <param name="slot">The link's slot name.</param>
    /// <returns>The scope.</returns>
    public static OntologyScope Link(string slot) => new(OntologyScopeKind.Link, slot);

    /// <summary>Every thing of one source.</summary>
    /// <param name="source">The source as <c>neurail.source</c> names it.</param>
    /// <returns>The scope.</returns>
    public static OntologyScope Source(string source) => new(OntologyScopeKind.Source, source);
}

/// <summary>How a part differs from NeuRail's suggestion.</summary>
public enum OntologyChangeKind
{
    /// <summary>The user added it; NeuRail never suggested it, so it has no reset.</summary>
    Added,

    /// <summary>The user changed what NeuRail suggested.</summary>
    Changed,

    /// <summary>NeuRail suggested it and the document doesn't have it.</summary>
    Removed,
}

/// <summary>One difference between a document and its suggested baseline.</summary>
/// <param name="Kind">How it differs.</param>
/// <param name="Scope">The part, to reset with <see cref="OntologyDiff.Reset"/> (not for <see cref="OntologyChangeKind.Added"/>).</param>
/// <param name="Message">The difference in plain words.</param>
public sealed record OntologyChange(OntologyChangeKind Kind, OntologyScope Scope, string Message);

/// <summary>
/// Compares an ontology with NeuRail's suggested baseline and resets a chosen part to it (spec §5.3, Q-O4). Things
/// pair by name, or, when the user renamed one, by the source and table it lives in. A reset replaces only its scope;
/// links the user added that the baseline doesn't have are kept, unless the scope is the whole ontology and the caller
/// asks to drop them. A thing keeps its name, since links refer to it.
/// </summary>
public static class OntologyDiff
{
    /// <summary>The differences, things first, then slots.</summary>
    /// <param name="document">The user's document.</param>
    /// <param name="suggested">The suggested baseline.</param>
    /// <returns>The differences; none when the document is the suggestion.</returns>
    public static IReadOnlyList<OntologyChange> Compare(OntologyDocument document, OntologyDocument suggested)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(suggested);
        var changes = new List<OntologyChange>();
        var pairs = Pairs(document, suggested);
        foreach (var (name, thing) in document.Classes)
        {
            if (!pairs.TryGetValue(name, out var match))
            {
                changes.Add(new(OntologyChangeKind.Added, OntologyScope.ForThing(name), $"{name} was added; NeuRail didn't suggest it."));
            }
            else if (!WithoutAddedLinks(document, thing, suggested.Classes[match]).Equals(suggested.Classes[match]))
            {
                changes.Add(new(OntologyChangeKind.Changed, OntologyScope.ForThing(name), match == name ? $"{name} differs from NeuRail's suggestion." : $"{name} differs from NeuRail's suggestion {match}."));
            }
        }

        var paired = pairs.Values.ToHashSet(StringComparer.Ordinal);
        changes.AddRange(suggested.Classes.Keys.Where(name => !paired.Contains(name))
            .Select(name => new OntologyChange(OntologyChangeKind.Removed, OntologyScope.ForThing(name), $"NeuRail suggested {name}; the ontology doesn't have it.")));

        foreach (var (name, slot) in document.Slots)
        {
            var scope = SlotScope(document, name, slot);
            if (suggested.Slots.Find(name) is not { } baseline)
            {
                changes.Add(new(OntologyChangeKind.Added, scope, $"{name} was added; NeuRail didn't suggest it."));
            }
            else if (!slot.Equals(baseline))
            {
                changes.Add(new(OntologyChangeKind.Changed, scope, $"{name} differs from NeuRail's suggestion."));
            }
        }

        changes.AddRange(suggested.Slots.Where(pair => !document.Slots.ContainsKey(pair.Key))
            .Select(pair => new OntologyChange(OntologyChangeKind.Removed, SlotScope(suggested, pair.Key, pair.Value), $"NeuRail suggested {pair.Key}; the ontology doesn't have it.")));
        return changes;
    }

    /// <summary>Whether NeuRail suggested the part, so it can be reset.</summary>
    /// <param name="document">The user's document.</param>
    /// <param name="suggested">The suggested baseline.</param>
    /// <param name="scope">The part.</param>
    /// <returns><see langword="false"/> for a part added by hand.</returns>
    public static bool CanReset(OntologyDocument document, OntologyDocument suggested, OntologyScope scope)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(suggested);
        ArgumentNullException.ThrowIfNull(scope);
        return scope.Kind switch
        {
            OntologyScopeKind.Whole => true,
            OntologyScopeKind.Thing => scope.Name is { } name && (Pairs(document, suggested).ContainsKey(name) || suggested.Classes.ContainsKey(name)),
            OntologyScopeKind.Source => suggested.Classes.Values.Any(thing => SameText(thing.Annotation(OntologyAnnotations.Source), scope.Name)),
            _ => scope.Name is { } slot && suggested.Slots.ContainsKey(slot),
        };
    }

    /// <summary>Resets a part to NeuRail's suggestion.</summary>
    /// <param name="document">The user's document.</param>
    /// <param name="suggested">The suggested baseline.</param>
    /// <param name="scope">The part.</param>
    /// <param name="keepAddedLinks">For the whole ontology: keep the links the user added between things NeuRail suggested.</param>
    /// <returns>The new document; the same one when the part can't be reset (<see cref="CanReset"/>).</returns>
    public static OntologyDocument Reset(OntologyDocument document, OntologyDocument suggested, OntologyScope scope, bool keepAddedLinks = true)
    {
        if (!CanReset(document, suggested, scope))
        {
            return document;
        }

        return scope.Kind switch
        {
            OntologyScopeKind.Whole => Whole(document, suggested, keepAddedLinks),
            OntologyScopeKind.Thing => Thing(document, suggested, scope.Name!),
            OntologyScopeKind.Source => Source(document, suggested, scope.Name!),
            _ => Slot(document, suggested, scope.Name!, scope.Thing),
        };
    }

    private static OntologyScope SlotScope(OntologyDocument document, string name, OntologySlot slot) =>
        document.IsLink(slot)
            ? OntologyScope.Link(name)
            : OntologyScope.Detail(document.Classes.FirstOrDefault(pair => pair.Value.Slots.Contains(name, StringComparer.Ordinal)).Key, name);

    // Each document thing and the suggested thing it stands for: by name, or by the source and table it lives in.
    private static Dictionary<string, string> Pairs(OntologyDocument document, OntologyDocument suggested)
    {
        var pairs = new Dictionary<string, string>(StringComparer.Ordinal);
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in document.Classes.Keys.Where(suggested.Classes.ContainsKey))
        {
            pairs[name] = name;
            taken.Add(name);
        }

        foreach (var (name, thing) in document.Classes.Where(pair => !pairs.ContainsKey(pair.Key)))
        {
            var source = thing.Annotation(OntologyAnnotations.Source);
            var table = thing.Annotation(OntologyAnnotations.Table);
            if (source is null || table is null)
            {
                continue;
            }

            var matches = suggested.Classes.Where(pair => !taken.Contains(pair.Key)
                && SameText(pair.Value.Annotation(OntologyAnnotations.Source), source) && SameText(pair.Value.Annotation(OntologyAnnotations.Table), table)).ToList();
            if (matches.Count == 1)
            {
                pairs[name] = matches[0].Key;
                taken.Add(matches[0].Key);
            }
        }

        return pairs;
    }

    private static bool SameText(string? a, string? b) => a is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // The thing without the links the user added, to compare it with what NeuRail suggested.
    private static OntologyClass WithoutAddedLinks(OntologyDocument document, OntologyClass thing, OntologyClass baseline) =>
        thing with { Slots = [.. thing.Slots.Where(slot => baseline.Slots.Contains(slot, StringComparer.Ordinal) || !IsLinkSlot(document, slot))] };

    private static bool IsLinkSlot(OntologyDocument document, string slot) => document.Slots.Find(slot) is { } found && document.IsLink(found);

    private static OntologyDocument Thing(OntologyDocument document, OntologyDocument suggested, string name)
    {
        var pairs = Pairs(document, suggested);
        var match = pairs.GetValueOrDefault(name) ?? name;
        var baseline = suggested.Classes[match];
        var current = document.Classes.Find(name);
        var added = current is null ? [] : current.Slots.Where(slot => !baseline.Slots.Contains(slot, StringComparer.Ordinal) && IsLinkSlot(document, slot)).ToList();
        var result = document with { Classes = document.Classes.SetItem(name, baseline with { Slots = [.. baseline.Slots, .. added] }) };
        foreach (var slot in baseline.Slots.Where(suggested.Slots.ContainsKey))
        {
            result = result with { Slots = result.Slots.SetItem(slot, InDocument(suggested.Slots[slot], pairs)) };
        }

        return result;
    }

    // A suggested slot with its link range renamed to the document's name for that thing.
    private static OntologySlot InDocument(OntologySlot slot, Dictionary<string, string> pairs) =>
        slot.Range is { } range && pairs.FirstOrDefault(pair => pair.Value == range && pair.Key != range).Key is { } own ? slot with { Range = own } : slot;

    private static OntologyDocument Source(OntologyDocument document, OntologyDocument suggested, string source)
    {
        var pairs = Pairs(document, suggested);
        var result = document;
        foreach (var (name, thing) in suggested.Classes.Where(pair => SameText(pair.Value.Annotation(OntologyAnnotations.Source), source)))
        {
            var own = pairs.FirstOrDefault(pair => pair.Value == name).Key ?? name;
            result = Thing(result, suggested, own);
        }

        return result;
    }

    private static OntologyDocument Slot(OntologyDocument document, OntologyDocument suggested, string slot, string? thing)
    {
        var pairs = Pairs(document, suggested);
        var result = document with { Slots = document.Slots.SetItem(slot, InDocument(suggested.Slots[slot], pairs)) };
        foreach (var (name, current) in document.Classes)
        {
            if (thing is not null && name != thing)
            {
                continue;
            }

            var baseline = suggested.Classes.Find(pairs.GetValueOrDefault(name) ?? name);
            if (baseline is null || !baseline.Slots.Contains(slot, StringComparer.Ordinal))
            {
                continue;
            }

            var usage = baseline.SlotUsage.Find(slot) is { } suggestedUsage ? current.SlotUsage.SetItem(slot, suggestedUsage) : current.SlotUsage.Remove(slot);
            var slots = current.Slots.Contains(slot, StringComparer.Ordinal) ? current.Slots : [.. current.Slots, slot];
            result = result with { Classes = result.Classes.SetItem(name, current with { Slots = slots, SlotUsage = usage }) };
        }

        return result;
    }

    private static OntologyDocument Whole(OntologyDocument document, OntologyDocument suggested, bool keepAddedLinks)
    {
        var result = suggested with { Id = document.Id ?? suggested.Id, Name = document.Name ?? suggested.Name };
        if (!keepAddedLinks)
        {
            return result;
        }

        var pairs = Pairs(document, suggested);
        foreach (var (name, thing) in document.Classes)
        {
            if (!pairs.TryGetValue(name, out var match))
            {
                continue;
            }

            foreach (var slot in thing.Slots.Where(slot => !suggested.Slots.ContainsKey(slot) && document.Slots.Find(slot) is { Range: { } range } link
                && document.IsLink(link) && pairs.ContainsKey(range)))
            {
                // The link points at a thing of the document; in the suggestion that thing may have NeuRail's name.
                var link = document.Slots[slot];
                result = result with
                {
                    Slots = result.Slots.SetItem(slot, link with { Range = pairs[link.Range!] }),
                    Classes = result.Classes.SetItem(match, result.Classes[match] with { Slots = [.. result.Classes[match].Slots, slot] }),
                };
            }
        }

        return result;
    }
}
