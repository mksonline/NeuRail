namespace NeuRail.Core.Ontology;

/// <summary>
/// An ontology (R2.19, spec §5.4, DEC-069): what a workspace's data means and how its sources connect, as a LinkML
/// subset. Things are <see cref="Classes"/>, details and links are <see cref="Slots"/> (a link is a slot whose range is a
/// class), and where each lives in a source is in <c>neurail.*</c> annotations (<see cref="OntologyAnnotations"/>).
/// Immutable: change it with <c>with</c>. Keys NeuRail doesn't use are kept in <see cref="Extra"/> and written back
/// unchanged. Read and write it with <see cref="OntologySerializer"/>; check it with <see cref="OntologyValidator"/>.
/// </summary>
/// <remarks>Equality compares every part, in order; lists and maps compare by their contents.</remarks>
public sealed record OntologyDocument
{
    /// <summary>The empty document.</summary>
    public static OntologyDocument Empty { get; } = new();

    /// <summary>The document's URI, such as <c>https://neurail.local/onto/sales</c>.</summary>
    public string? Id { get; init; }

    /// <summary>The document's own name, such as <c>sales</c>.</summary>
    public string? Name { get; init; }

    /// <summary>What the ontology describes, in plain words.</summary>
    public string? Description { get; init; }

    /// <summary>Other workspace ontologies by name, and <c>linkml:types</c>.</summary>
    public IReadOnlyList<string> Imports { get; init; } = [];

    /// <summary>The range of a slot that names none, such as <c>string</c>.</summary>
    public string? DefaultRange { get; init; }

    /// <summary>The things, by name.</summary>
    public OntologyMap<OntologyClass> Classes { get; init; } = OntologyMap<OntologyClass>.Empty;

    /// <summary>The details and links, by name.</summary>
    public OntologyMap<OntologySlot> Slots { get; init; } = OntologyMap<OntologySlot>.Empty;

    /// <summary>Types derived from LinkML's built-in types, by name.</summary>
    public OntologyMap<OntologyType> Types { get; init; } = OntologyMap<OntologyType>.Empty;

    /// <summary>Lists of allowed values, by name.</summary>
    public OntologyMap<OntologyEnum> Enums { get; init; } = OntologyMap<OntologyEnum>.Empty;

    /// <summary>Top-level keys NeuRail doesn't use, kept as written.</summary>
    public OntologyMap<OntologyValue> Extra { get; init; } = OntologyMap<OntologyValue>.Empty;

    /// <summary>Whether a slot is a link: its range is a class of this document.</summary>
    /// <param name="slot">The slot.</param>
    /// <returns><see langword="true"/> for a link.</returns>
    public bool IsLink(OntologySlot slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        return slot.Range is { } range && Classes.ContainsKey(range);
    }

    /// <summary>The slot a class uses under a name: the top-level slot with the class's <c>slot_usage</c> laid over it.</summary>
    /// <param name="className">The class's name.</param>
    /// <param name="slotName">The slot's name.</param>
    /// <returns>The slot, or <see langword="null"/> when neither defines it.</returns>
    public OntologySlot? SlotOf(string className, string slotName)
    {
        var slot = Slots.Find(slotName);
        var usage = Classes.Find(className)?.SlotUsage.Find(slotName);
        return usage is null ? slot : slot is null ? usage : slot.Over(usage);
    }

    /// <summary>
    /// Whether a thing, or one of its details or links, is confirmed, so Chat and QueryGuard may use it (spec §5.2:
    /// drafts don't count). A thing is confirmed unless its <c>neurail.status</c> is <c>draft</c>. A detail follows its
    /// own status, or its thing's when it has none. A link needs its own status (none means the user wrote it) and both
    /// things confirmed.
    /// </summary>
    /// <param name="className">The thing's name.</param>
    /// <param name="slotName">A detail or link of the thing; <see langword="null"/> for the thing itself.</param>
    /// <returns><see langword="true"/> when confirmed; <see langword="false"/> for a draft or an unknown name.</returns>
    public bool IsConfirmed(string className, string? slotName = null)
    {
        if (Classes.Find(className) is not { IsConfirmed: true })
        {
            return false;
        }

        if (slotName is null)
        {
            return true;
        }

        return SlotNamesOf(className).Contains(slotName, StringComparer.Ordinal) && SlotOf(className, slotName) is { } slot && IsConfirmed(slot);
    }

    // The status of a slot already found on a confirmed thing, for loops over all of a thing's slots.
    internal bool IsConfirmed(OntologySlot slot)
    {
        var status = slot.Annotation(OntologyAnnotations.Status);
        return IsLink(slot)
            ? OntologyAnnotations.IsConfirmed(status, true) && Classes[slot.Range!].IsConfirmed
            : OntologyAnnotations.IsConfirmed(status, true);
    }

    /// <summary>The names of the slots a class has, its own first, then those of its <c>is_a</c> parents, each once.</summary>
    /// <param name="className">The class's name.</param>
    /// <returns>The slot names; empty for an unknown class.</returns>
    public IReadOnlyList<string> SlotNamesOf(string className)
    {
        var names = new List<string>();
        var known = new HashSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var current = Classes.Find(className); current is not null && seen.Count < Classes.Count + 1;)
        {
            names.AddRange(current.Slots.Where(known.Add));
            if (current.IsA is not { } parent || !seen.Add(parent))
            {
                break;
            }

            current = Classes.Find(parent);
        }

        return names;
    }

    /// <summary>The detail that says which one a row is: the first of a class's slots that is an identifier.</summary>
    /// <param name="className">The class's name.</param>
    /// <returns>The slot's name, or <see langword="null"/> when the class has none, or is unknown.</returns>
    public string? IdentifierOf(string className) => SlotNamesOf(className).FirstOrDefault(slot => SlotOf(className, slot)?.Identifier == true);

    /// <summary>The column a thing is made from: one of the thing per distinct, non-empty value of it (<see cref="OntologyAnnotations.ValuesOf"/>).</summary>
    /// <param name="className">The class's name.</param>
    /// <returns>The column, or <see langword="null"/> for a thing that is its table's rows, or an unknown class.</returns>
    public string? ValuesOf(string className) =>
        Classes.Find(className)?.Annotation(OntologyAnnotations.ValuesOf)?.Trim() is { Length: > 0 } column ? column : null;

    /// <summary>Where a thing lives: its source, its table, and its column when it is made from one.</summary>
    /// <param name="className">The class's name.</param>
    /// <returns>The home, or <see langword="null"/> when the class is unknown or names no source or table.</returns>
    public OntologyHome? HomeOf(string className) =>
        Classes.Find(className) is { } thing && thing.Annotation(OntologyAnnotations.Source) is { Length: > 0 } source && thing.Annotation(OntologyAnnotations.Table) is { Length: > 0 } table
            ? new OntologyHome(source, table, ValuesOf(className))
            : null;

    /// <inheritdoc />
    public bool Equals(OntologyDocument? other) =>
        other is not null && Id == other.Id && Name == other.Name && Description == other.Description && Imports.SequenceEqual(other.Imports)
        && DefaultRange == other.DefaultRange && Classes.Equals(other.Classes) && Slots.Equals(other.Slots) && Types.Equals(other.Types)
        && Enums.Equals(other.Enums) && Extra.Equals(other.Extra);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Id, Name, Classes, Slots);
}

/// <summary>A thing, such as Customer (LinkML class).</summary>
public sealed record OntologyClass
{
    /// <summary>One sentence on what one of these is.</summary>
    public string? Description { get; init; }

    /// <summary>Other words for it, such as client or account holder.</summary>
    public IReadOnlyList<string> Aliases { get; init; } = [];

    /// <summary>The class it is a kind of.</summary>
    public string? IsA { get; init; }

    /// <summary>The names of its details and links, in order.</summary>
    public IReadOnlyList<string> Slots { get; init; } = [];

    /// <summary>How it narrows a slot for itself, by slot name.</summary>
    public OntologyMap<OntologySlot> SlotUsage { get; init; } = OntologyMap<OntologySlot>.Empty;

    /// <summary>Where it lives and its state (<see cref="OntologyAnnotations"/>).</summary>
    public OntologyMap<OntologyValue> Annotations { get; init; } = OntologyMap<OntologyValue>.Empty;

    /// <summary>Keys NeuRail doesn't use, kept as written.</summary>
    public OntologyMap<OntologyValue> Extra { get; init; } = OntologyMap<OntologyValue>.Empty;

    /// <summary>An annotation's text.</summary>
    /// <param name="key">The annotation, such as <see cref="OntologyAnnotations.Table"/>.</param>
    /// <returns>Its text, or <see langword="null"/> when it is absent or not text.</returns>
    public string? Annotation(string key) => OntologyAnnotations.Text(Annotations, key);

    /// <summary>A copy with an annotation set, or removed when <paramref name="value"/> is <see langword="null"/>.</summary>
    /// <param name="key">The annotation.</param>
    /// <param name="value">Its text.</param>
    /// <returns>The new class.</returns>
    public OntologyClass WithAnnotation(string key, string? value) => this with { Annotations = OntologyAnnotations.Set(Annotations, key, value) };

    /// <summary>Whether the user confirmed it: its <c>neurail.status</c> is <c>confirmed</c>, or it has none.</summary>
    public bool IsConfirmed => OntologyAnnotations.IsConfirmed(Annotation(OntologyAnnotations.Status), true);

    /// <inheritdoc />
    public bool Equals(OntologyClass? other) =>
        other is not null && Description == other.Description && Aliases.SequenceEqual(other.Aliases) && IsA == other.IsA && Slots.SequenceEqual(other.Slots)
        && SlotUsage.Equals(other.SlotUsage) && Annotations.Equals(other.Annotations) && Extra.Equals(other.Extra);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Description, IsA, Slots.Count);
}

/// <summary>A detail, such as name, or a link, such as customer (LinkML slot).</summary>
public sealed record OntologySlot
{
    /// <summary>What it holds, in plain words.</summary>
    public string? Description { get; init; }

    /// <summary>
    /// For a link, what its arrow says, such as "reports to": 1 to <see cref="OntologyLimits.MaxTitleLength"/> characters
    /// on one line. A detail keeps one too, unused.
    /// </summary>
    public string? Title { get; init; }

    /// <summary>Other words for it: "employee number" for a detail, "boss" for a link.</summary>
    public IReadOnlyList<string> Aliases { get; init; } = [];

    /// <summary>Its type (<c>string</c>, <c>integer</c>…), an enum, or for a link the class it points to.</summary>
    public string? Range { get; init; }

    /// <summary>Whether it identifies one of its class.</summary>
    public bool? Identifier { get; init; }

    /// <summary>Whether every one of its class has it.</summary>
    public bool? Required { get; init; }

    /// <summary>Whether it holds more than one value.</summary>
    public bool? Multivalued { get; init; }

    /// <summary>The fewest values it holds.</summary>
    public int? MinimumCardinality { get; init; }

    /// <summary>The most values it holds.</summary>
    public int? MaximumCardinality { get; init; }

    /// <summary>A regular expression its text values match.</summary>
    public string? Pattern { get; init; }

    /// <summary>Where it lives and its state (<see cref="OntologyAnnotations"/>).</summary>
    public OntologyMap<OntologyValue> Annotations { get; init; } = OntologyMap<OntologyValue>.Empty;

    /// <summary>Keys NeuRail doesn't use, kept as written.</summary>
    public OntologyMap<OntologyValue> Extra { get; init; } = OntologyMap<OntologyValue>.Empty;

    /// <summary>An annotation's text.</summary>
    /// <param name="key">The annotation, such as <see cref="OntologyAnnotations.Column"/>.</param>
    /// <returns>Its text, or <see langword="null"/> when it is absent or not text.</returns>
    public string? Annotation(string key) => OntologyAnnotations.Text(Annotations, key);

    /// <summary>A copy with an annotation set, or removed when <paramref name="value"/> is <see langword="null"/>.</summary>
    /// <param name="key">The annotation.</param>
    /// <param name="value">Its text.</param>
    /// <returns>The new slot.</returns>
    public OntologySlot WithAnnotation(string key, string? value) => this with { Annotations = OntologyAnnotations.Set(Annotations, key, value) };

    /// <summary>
    /// This slot with another's settings laid over it: each setting the other has wins. An empty list of
    /// <see cref="Aliases"/> counts as none set, so it leaves this slot's.
    /// </summary>
    /// <param name="usage">The narrowing, such as a class's <c>slot_usage</c> entry.</param>
    /// <returns>The combined slot.</returns>
    public OntologySlot Over(OntologySlot usage)
    {
        ArgumentNullException.ThrowIfNull(usage);
        var annotations = Annotations;
        foreach (var (key, value) in usage.Annotations)
        {
            annotations = annotations.SetItem(key, value);
        }

        return this with
        {
            Description = usage.Description ?? Description,
            Title = usage.Title ?? Title,
            Aliases = usage.Aliases.Count > 0 ? usage.Aliases : Aliases,
            Range = usage.Range ?? Range,
            Identifier = usage.Identifier ?? Identifier,
            Required = usage.Required ?? Required,
            Multivalued = usage.Multivalued ?? Multivalued,
            MinimumCardinality = usage.MinimumCardinality ?? MinimumCardinality,
            MaximumCardinality = usage.MaximumCardinality ?? MaximumCardinality,
            Pattern = usage.Pattern ?? Pattern,
            Annotations = annotations,
        };
    }

    /// <inheritdoc />
    public bool Equals(OntologySlot? other) =>
        other is not null && Description == other.Description && Title == other.Title && Aliases.SequenceEqual(other.Aliases) && Range == other.Range && Identifier == other.Identifier && Required == other.Required
        && Multivalued == other.Multivalued && MinimumCardinality == other.MinimumCardinality && MaximumCardinality == other.MaximumCardinality
        && Pattern == other.Pattern && Annotations.Equals(other.Annotations) && Extra.Equals(other.Extra);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Description, Title, Aliases.Count, Range, Identifier, Required, Multivalued);
}

/// <summary>A type derived from one of LinkML's built-in types (spec §5.4: built-ins only).</summary>
public sealed record OntologyType
{
    /// <summary>What it holds, in plain words.</summary>
    public string? Description { get; init; }

    /// <summary>The built-in type it narrows, such as <c>string</c>.</summary>
    public string? TypeOf { get; init; }

    /// <summary>Its URI.</summary>
    public string? Uri { get; init; }

    /// <summary>A regular expression its values match.</summary>
    public string? Pattern { get; init; }

    /// <summary>Keys NeuRail doesn't use, kept as written.</summary>
    public OntologyMap<OntologyValue> Extra { get; init; } = OntologyMap<OntologyValue>.Empty;

    /// <inheritdoc />
    public bool Equals(OntologyType? other) =>
        other is not null && Description == other.Description && TypeOf == other.TypeOf && Uri == other.Uri && Pattern == other.Pattern && Extra.Equals(other.Extra);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Description, TypeOf, Uri);
}

/// <summary>A list of allowed values, such as an order's status.</summary>
public sealed record OntologyEnum
{
    /// <summary>What it lists, in plain words.</summary>
    public string? Description { get; init; }

    /// <summary>The allowed values, by value.</summary>
    public OntologyMap<OntologyPermissibleValue> PermissibleValues { get; init; } = OntologyMap<OntologyPermissibleValue>.Empty;

    /// <summary>Keys NeuRail doesn't use, kept as written.</summary>
    public OntologyMap<OntologyValue> Extra { get; init; } = OntologyMap<OntologyValue>.Empty;

    /// <inheritdoc />
    public bool Equals(OntologyEnum? other) =>
        other is not null && Description == other.Description && PermissibleValues.Equals(other.PermissibleValues) && Extra.Equals(other.Extra);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Description, PermissibleValues.Count);
}

/// <summary>One allowed value of an <see cref="OntologyEnum"/>.</summary>
public sealed record OntologyPermissibleValue
{
    /// <summary>What it means, in plain words.</summary>
    public string? Description { get; init; }

    /// <summary>Keys NeuRail doesn't use (such as <c>meaning</c>), kept as written.</summary>
    public OntologyMap<OntologyValue> Extra { get; init; } = OntologyMap<OntologyValue>.Empty;

    /// <inheritdoc />
    public bool Equals(OntologyPermissibleValue? other) => other is not null && Description == other.Description && Extra.Equals(other.Extra);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Description, Extra.Count);
}
