using System.Globalization;
using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>
/// Which things and links the paths of one document are about, for its problems and for the line someone clicked. A path in a
/// class is about that thing, or about its link when it names one; a path in a slot is about every thing or link that uses
/// the slot (spec §6.3). Who uses a slot is worked out once.
/// </summary>
/// <param name="document">The document.</param>
public sealed class OntologyParts(OntologyDocument document)
{
    private readonly Lazy<ILookup<string, OntologySelection>> _users = new(() => document.Classes.Keys
        .SelectMany(thing => document.SlotNamesOf(thing).Select(slot => (thing, slot)))
        .ToLookup(each => each.slot, each => document.SlotOf(each.thing, each.slot) is { } used && document.IsLink(used)
            ? OntologySelection.OfLink(each.thing, each.slot) : OntologySelection.OfThing(each.thing), StringComparer.Ordinal));

    /// <summary>What a path is about.</summary>
    /// <param name="path">The path, such as an issue's; <see langword="null"/> for the whole document.</param>
    /// <returns>The parts; empty when the path is about the document itself.</returns>
    public IReadOnlyList<OntologySelection> At(string? path)
    {
        if (path is null)
        {
            return [];
        }

        var (thing, rest) = Named(path, "classes.", document.Classes.Keys);
        if (thing is not null)
        {
            return [rest == "is_a" ? OntologySelection.OfKind(thing) : LinkIn(thing, rest) is { } link ? OntologySelection.OfLink(thing, link) : OntologySelection.OfThing(thing)];
        }

        return Named(path, "slots.", document.Slots.Keys).Name is { } slot ? [.. _users.Value[slot].Distinct()] : [];
    }

    // The name a path starts with, and what follows it. A name may hold dots, so the longest that fits wins.
    private static (string? Name, string After) Named(string path, string section, IEnumerable<string> names)
    {
        if (!path.StartsWith(section, StringComparison.Ordinal))
        {
            return (null, string.Empty);
        }

        var tail = path[section.Length..];
        var name = names.Where(each => tail.StartsWith(each, StringComparison.Ordinal) && (tail.Length == each.Length || tail[each.Length] is '.' or '['))
            .MaxBy(each => each.Length);
        return (name, name is null ? string.Empty : tail[name.Length..].TrimStart('.'));
    }

    // slots[2], slot_usage.manager.title and manager all name the slot of a thing.
    private string? LinkIn(string thing, string rest)
    {
        string? slot;
        if (rest.StartsWith("slots[", StringComparison.Ordinal))
        {
            var close = rest.IndexOf(']', StringComparison.Ordinal);
            var own = document.Classes[thing].Slots;
            slot = close > 6 && int.TryParse(rest.AsSpan(6, close - 6), NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index < own.Count
                ? own[index]
                : null;
        }
        else
        {
            var tail = rest.StartsWith("slot_usage.", StringComparison.Ordinal) ? rest["slot_usage.".Length..] : rest;
            slot = Named(tail, string.Empty, document.SlotNamesOf(thing)).Name;
        }

        return slot is not null && document.SlotOf(thing, slot) is { } used && document.IsLink(used) ? slot : null;
    }
}
