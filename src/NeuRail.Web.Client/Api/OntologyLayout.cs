using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NeuRail.Web.Client.Api;

/// <summary>Where a thing's circle is on the graph, and its colour.</summary>
/// <param name="X">The centre, from the left.</param>
/// <param name="Y">The centre, from the top.</param>
/// <param name="Colour">The colour's number, from 0 to 7; never a CSS value.</param>
/// <param name="Of">Where the thing lives, as a short hash, so it is found again under another name; <see langword="null"/> when it lives nowhere, and in pictures saved before.</param>
public sealed record ThingPlace(double X, double Y, int Colour, string? Of = null);

/// <summary>
/// An ontology's saved picture (DEC-125, spec §5.8): places, colours, collapsed boxes and dismissed suggestions, one small
/// JSON value beside the document, shared by the workspace. It says nothing about what the ontology means, so it is never
/// in the YAML or the export and never marks the ontology unsaved. The server checks it with <see cref="TryValidate"/>;
/// <see cref="Read"/> never throws, so a picture nobody can read only means things are laid out afresh.
/// </summary>
public sealed class OntologyLayout
{
    /// <summary>The most things, boxes or dismissed suggestions a picture holds.</summary>
    public const int MaxEntries = 500;

    /// <summary>The longest name of a thing or a source.</summary>
    public const int MaxNameLength = 128;

    /// <summary>The longest key of a dismissed suggestion: up to three names with their kind.</summary>
    public const int MaxKeyLength = 512;

    /// <summary>How far from the middle a place may be.</summary>
    public const double MaxCoordinate = 100_000;

    /// <summary>How many colours there are.</summary>
    public const int Colours = 8;

    /// <summary>The largest picture, in bytes of UTF-8.</summary>
    public const int MaxBytes = 64 * 1024;

    private const int CurrentVersion = 1;

    private const int MaxOfLength = 32;

    // Reading forgives what it doesn't know (a later version's keys); checking doesn't, so nothing else is ever stored.
    private static readonly JsonSerializerOptions Reading = new(JsonSerializerDefaults.Web) { MaxDepth = 8 };

    private static readonly JsonSerializerOptions Checking = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 8,
        NumberHandling = JsonNumberHandling.Strict,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    /// <summary>A picture with nothing in it.</summary>
    public static OntologyLayout Empty { get; } = new();

    /// <summary>Each thing's place, by its name.</summary>
    public ImmutableDictionary<string, ThingPlace> Things { get; init; } = ImmutableDictionary.Create<string, ThingPlace>(StringComparer.Ordinal);

    /// <summary>The sources whose boxes are collapsed.</summary>
    public ImmutableHashSet<string> Collapsed { get; init; } = ImmutableHashSet.Create<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The suggestions someone dismissed, by key.</summary>
    public ImmutableHashSet<string> Dismissed { get; init; } = ImmutableHashSet.Create<string>(StringComparer.Ordinal);

    /// <summary>Reads a saved picture; what it can't use is dropped.</summary>
    /// <param name="json">The JSON, or <see langword="null"/> before the first save.</param>
    /// <returns>The picture; <see cref="Empty"/> for text that isn't one.</returns>
    public static OntologyLayout Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxBytes)
        {
            return Empty;
        }

        try
        {
            return JsonSerializer.Deserialize<Stored>(json, Reading) is { } stored
                ? new OntologyLayout
                {
                    Things = (stored.Things ?? []).Where(pair => ThingProblem(pair.Key, pair.Value) is null).Take(MaxEntries)
                        .ToImmutableDictionary(pair => pair.Key, pair => new ThingPlace(pair.Value!.X, pair.Value.Y, pair.Value.Colour, pair.Value.Of), StringComparer.Ordinal),
                    Collapsed = Usable(stored.Collapsed, MaxNameLength).ToImmutableHashSet(StringComparer.OrdinalIgnoreCase),
                    Dismissed = Usable(stored.Dismissed, MaxKeyLength).ToImmutableHashSet(StringComparer.Ordinal),
                }
                : Empty;
        }
        catch (JsonException)
        {
            return Empty;
        }
    }

    /// <summary>Checks a picture before it is stored: its shape, its limits and nothing else in it.</summary>
    /// <param name="json">The JSON.</param>
    /// <param name="problem">What is wrong, in words; <see langword="null"/> when it is fine.</param>
    /// <returns><see langword="true"/> when it may be stored.</returns>
    public static bool TryValidate(string? json, out string? problem)
    {
        problem = Problem(json);
        return problem is null;
    }

    /// <summary>The picture as JSON, its entries in name order so the same picture is always the same text.</summary>
    /// <returns>The JSON.</returns>
    public string Write() => JsonSerializer.Serialize(
        new Stored(
            Things.OrderBy(pair => pair.Key, StringComparer.Ordinal).ToDictionary(pair => pair.Key, StoredPlace? (pair) => new StoredPlace(pair.Value.X, pair.Value.Y, pair.Value.Colour, pair.Value.Of), StringComparer.Ordinal),
            [.. Collapsed.Order(StringComparer.Ordinal)],
            [.. Dismissed.Order(StringComparer.Ordinal)],
            CurrentVersion),
        Reading);

    /// <summary>The picture with one thing placed.</summary>
    /// <param name="thing">The thing.</param>
    /// <param name="place">Its place and colour.</param>
    /// <returns>The new picture.</returns>
    public OntologyLayout With(string thing, ThingPlace place) => Copy(Things.SetItem(thing, place));

    /// <summary>The picture after a thing got another name: it stays where it was.</summary>
    /// <param name="from">The old name.</param>
    /// <param name="to">The new name.</param>
    /// <returns>The new picture; the same one when the thing had no place.</returns>
    public OntologyLayout Renamed(string from, string to) =>
        Things.TryGetValue(from, out var place) ? Copy(Things.Remove(from).SetItem(to, place)) : this;

    /// <summary>The picture without the things an ontology no longer has.</summary>
    /// <param name="document">The ontology.</param>
    /// <returns>The new picture.</returns>
    public OntologyLayout Pruned(Core.Ontology.OntologyDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Copy(Things.RemoveRange(Things.Keys.Where(thing => !document.Classes.ContainsKey(thing))));
    }

    /// <summary>The picture with a suggestion dismissed for good.</summary>
    /// <param name="suggestion">The suggestion's key.</param>
    /// <returns>The new picture; the same one when the key can't be stored, or as many are stored as fit.</returns>
    public OntologyLayout Dismiss(string suggestion)
    {
        ArgumentNullException.ThrowIfNull(suggestion);
        return suggestion.Length is 0 or > MaxKeyLength || Dismissed.Count >= MaxEntries || Dismissed.Contains(suggestion)
            ? this
            : new OntologyLayout { Things = Things, Collapsed = Collapsed, Dismissed = Dismissed.Add(suggestion) };
    }

    /// <summary>The picture with a source's box collapsed into one tile, or open again.</summary>
    /// <param name="source">The source.</param>
    /// <param name="collapsed">Whether it is collapsed.</param>
    /// <returns>The new picture; the same one when nothing changed.</returns>
    public OntologyLayout Collapse(string source, bool collapsed)
    {
        ArgumentNullException.ThrowIfNull(source);
        var boxes = collapsed ? (source.Length is 0 or > MaxNameLength || Collapsed.Count >= MaxEntries ? Collapsed : Collapsed.Add(source)) : Collapsed.Remove(source);
        return ReferenceEquals(boxes, Collapsed) ? this : new OntologyLayout { Things = Things, Collapsed = boxes, Dismissed = Dismissed };
    }

    private OntologyLayout Copy(ImmutableDictionary<string, ThingPlace> things) => new() { Things = things, Collapsed = Collapsed, Dismissed = Dismissed };

    private static IEnumerable<string> Usable(IEnumerable<string?>? names, int longest) =>
        (names ?? []).OfType<string>().Where(name => name.Length > 0 && name.Length <= longest).Take(MaxEntries);

    private static string? Problem(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return "Send the picture as JSON.";
        }

        if (json.Length > MaxBytes || Encoding.UTF8.GetByteCount(json) > MaxBytes)
        {
            return $"The picture is larger than {MaxBytes / 1024} KB.";
        }

        Stored? stored;
        try
        {
            stored = JsonSerializer.Deserialize<Stored>(json, Checking);
        }
        catch (JsonException)
        {
            return "The picture isn't JSON of the expected shape: things, collapsed, dismissed and version.";
        }

        if (stored is not { Version: CurrentVersion })
        {
            return $"The picture's version must be {CurrentVersion}.";
        }

        if (stored.Things?.Count > MaxEntries || stored.Collapsed?.Count > MaxEntries || stored.Dismissed?.Count > MaxEntries)
        {
            return $"The picture holds more than {MaxEntries} entries of one kind.";
        }

        return (stored.Things ?? []).Select(pair => ThingProblem(pair.Key, pair.Value)).FirstOrDefault(found => found is not null)
            ?? NamesProblem(stored.Collapsed, MaxNameLength) ?? NamesProblem(stored.Dismissed, MaxKeyLength);
    }

    private static string? NamesProblem(List<string?>? names, int longest) =>
        names?.Exists(name => string.IsNullOrEmpty(name) || name.Length > longest) == true ? $"A name in the picture is empty or longer than {longest} characters." : null;

    private static string? ThingProblem(string name, StoredPlace? place) =>
        name.Length is 0 or > MaxNameLength ? $"A thing's name in the picture is empty or longer than {MaxNameLength} characters."
        : place is null ? "A thing in the picture has no place."
        : !(Math.Abs(place.X) <= MaxCoordinate && Math.Abs(place.Y) <= MaxCoordinate) ? $"A place in the picture is outside ±{MaxCoordinate:0}."
        : place.Colour is < 0 or >= Colours ? $"A colour in the picture isn't a number from 0 to {Colours - 1}."
        : place.Of is { } of && (of.Length is 0 or > MaxOfLength || !of.All(char.IsAsciiHexDigitLower)) ? "A thing in the picture says where it lives in a way NeuRail doesn't write."
        : null;

    private sealed record StoredPlace(double X, double Y, int Colour, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Of = null);

    private sealed record Stored(Dictionary<string, StoredPlace?>? Things, List<string?>? Collapsed, List<string?>? Dismissed, int Version);
}
