using System.Globalization;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Infrastructure.Ontologies;

namespace NeuRail.Infrastructure.Descriptions;

/// <summary>A table or file to show as one thing.</summary>
/// <param name="Structure">Its structure now.</param>
/// <param name="Edits">What people said about it.</param>
/// <param name="Tagged">The columns NeuRail itself tags Confidential.</param>
internal sealed record MergeObject(SourceStructure Structure, SourceEdits Edits, IReadOnlySet<string> Tagged);

/// <summary>What a person's document says, taken apart again.</summary>
/// <param name="Edits">The new edits, in the objects' order.</param>
/// <param name="Problems">What the document says that a source's edits can't keep.</param>
/// <param name="Unreasoned">The details whose tag was lowered with no reason.</param>
/// <param name="Lowered">The lowerings, by the source's own names as the audit log words them, with their reasons.</param>
internal sealed record TakenEdits(
    IReadOnlyList<SourceEdits> Edits, IReadOnlyList<string> Problems, IReadOnlyList<string> Unreasoned, IReadOnlyList<(string Change, string Why)> Lowered);

/// <summary>
/// The edit layer laid over the generated one (R6.8, R6.10), and a saved document taken apart again. A column is known by
/// its name in the source, whatever its detail is called. Names, other names, descriptions, the status and the tag can be
/// edited; <see cref="Take"/> names anything else that differs, so nothing is lost silently.
/// </summary>
internal sealed class SourceMerge
{
    private const int MaxReason = 500;

    private readonly IReadOnlyList<MergeObject> _objects;
    private readonly List<Thing> _things = [];

    /// <summary>Lays the edits over what NeuRail finds.</summary>
    /// <param name="objects">The tables or files, all of one source.</param>
    public SourceMerge(IReadOnlyList<MergeObject> objects)
    {
        _objects = objects;
        var draft = SourceStructure.Document([.. objects.Select(each => each.Structure)]);

        // Names people gave come first; one of NeuRail's that is the same gets a number.
        var things = objects.Zip(draft.Classes.Keys, (each, name) => (each.Edits, Generated: name)).ToList();
        var given = Named(things, each => each.Edits.Name, each => each.Generated);
        foreach (var ((each, generated), name) in objects.Zip(draft.Classes.Keys).Zip(given))
        {
            _things.Add(new Thing(generated, name, draft.Classes[generated], Details(draft, generated, each)));
        }

        Generated = Build(draft, _things.Select(thing => (thing.Generated, thing.Class, thing.Details.Where(detail => !detail.IsGone).Select(detail => (detail.Generated, detail.Found)))));
        var renamed = _things.ToDictionary(thing => thing.Generated, thing => thing.Name, StringComparer.Ordinal);
        Document = Build(draft, _things.Zip(objects, (thing, each) => (
            thing.Name,
            Edited(thing.Class, each.Edits),
            thing.Details.Select(detail => (detail.Name, Edited(detail, renamed, each.Edits.Columns.GetValueOrDefault(detail.Column)))))));
    }

    /// <summary>What NeuRail finds by itself, its tags written on the details.</summary>
    public OntologyDocument Generated { get; }

    /// <summary>The same with the edits: what graph, panel and text show. An edited column that is gone stays in it.</summary>
    public OntologyDocument Document { get; }

    /// <summary>The names of the things in <see cref="Document"/>, in the objects' order.</summary>
    public IEnumerable<string> Names => _things.Select(thing => thing.Name);

    /// <summary>Takes a document that was <see cref="Document"/> and that a person changed apart into edits.</summary>
    /// <param name="sent">The document.</param>
    /// <returns>The edits, or what stands in their way.</returns>
    public TakenEdits Take(OntologyDocument sent)
    {
        var (problems, unreasoned, lowered) = (new List<string>(), new List<string>(), new List<(string, string)>());
        var found = _things.ConvertAll(thing => sent.Classes.Where(pair => Lives(pair.Value, thing.Class)).Select(pair => pair.Key).ToList());
        foreach (var (thing, names) in _things.Zip(found).Where(each => each.Second.Count != 1))
        {
            problems.Add($"{thing.Name} must stay in the document once, with its source and its table as they were.");
        }

        problems.AddRange(sent.Classes.Keys.Except(found.SelectMany(names => names), StringComparer.Ordinal).Select(name => $"{name} was added. Only the table or file itself can be a thing here."));
        problems.AddRange(sent.Slots.Keys.Where(name => !sent.Classes.Values.Any(thing => thing.Slots.Contains(name, StringComparer.Ordinal))).Select(name => $"{name} belongs to no thing."));
        if (Frame(sent) != Frame(Document))
        {
            problems.Add("The settings above the things, such as types and allowed values, can't be changed here.");
        }

        if (found.Exists(names => names.Count != 1))
        {
            return new TakenEdits([], problems, [], []);
        }

        var renamed = _things.Zip(found).ToDictionary(each => each.First.Generated, each => each.Second[0], StringComparer.Ordinal);
        var edits = _things.Zip(_objects, (thing, each) => TakeThing(thing, each, sent, renamed, problems, unreasoned, lowered)).ToList();
        return new TakenEdits(edits, problems, unreasoned, lowered);
    }

    private static SourceEdits TakeThing(
        Thing thing, MergeObject each, OntologyDocument sent, Dictionary<string, string> renamed, List<string> problems, List<string> unreasoned, List<(string, string)> lowered)
    {
        var name = renamed[thing.Generated];
        var now = sent.Classes[name];
        if (Rest(now) != Rest(thing.Class) || now.SlotUsage.Keys.Any(slot => !now.Slots.Contains(slot, StringComparer.Ordinal)))
        {
            problems.Add($"{name}: only its name, other names, description and status can be changed here.");
        }

        var columns = new Dictionary<string, ColumnEdit>(StringComparer.Ordinal);
        var left = now.Slots.ToList();
        foreach (var detail in thing.Details)
        {
            var reads = left.Where(slot => sent.SlotOf(name, slot) is { } found && OntologyNames.ColumnOf(slot, found) == detail.Column).ToList();
            left.RemoveAll(reads.Contains);
            if (reads.Count != 1)
            {
                // Taking a detail away whose column is gone is how its edits are dropped.
                if (reads.Count > 1 || !detail.IsGone)
                {
                    problems.Add(reads.Count > 1 ? $"{name}: more than one detail reads the column {detail.Column}." : $"{name}: the detail that reads the column {detail.Column} is gone. Turn it off instead.");
                }

                continue;
            }

            var edit = TakeDetail(detail, reads[0], sent.SlotOf(name, reads[0])!, each, name, renamed, problems, unreasoned, lowered);
            if (!edit.IsEmpty)
            {
                columns[detail.Column] = edit;
            }
        }

        problems.AddRange(left.Select(slot => $"{name}.{slot} reads no column of {each.Structure.Name}."));
        return new SourceEdits
        {
            Name = Name(name, thing.Name, thing.Generated, each.Edits.Name),
            Aliases = Words(now.Aliases),
            Description = Text(now.Description),
            Status = Status(now.Annotation(OntologyAnnotations.Status), thing.Class.Annotation(OntologyAnnotations.Status), each.Edits.Status),
            Columns = columns,
        };
    }

    private static ColumnEdit TakeDetail(
        Detail detail, string name, OntologySlot now, MergeObject each, string thing, Dictionary<string, string> renamed, List<string> problems, List<string> unreasoned, List<(string, string)> lowered)
    {
        var full = $"{thing}.{name}";
        var expected = Linked(detail.Found, renamed);
        if (Range(now) != Range(expected))
        {
            problems.Add($"{full}: its kind comes from the source and can't be changed here.");
        }

        if (now.Identifier == true != (expected.Identifier == true) || now.Required == true != (expected.Required == true))
        {
            problems.Add($"{full}: whether it is the ID or required comes from the source and can't be changed here.");
        }

        if (Rest(now) != Rest(expected))
        {
            problems.Add($"{full}: only its name, other names, description, status and tag can be changed here.");
        }

        var was = each.Edits.Columns.GetValueOrDefault(detail.Column);
        var edit = new ColumnEdit
        {
            Name = Name(name, detail.Name, detail.Generated, was?.Name),
            Aliases = Words(now.Aliases),
            Description = Text(now.Description),
            Status = Status(now.Annotation(OntologyAnnotations.Status), detail.Found.Annotation(OntologyAnnotations.Status), was?.Status),
        };
        var stated = OntologySensitivity.Label(now);
        if (stated is null && now.Annotations.ContainsKey(OntologyAnnotations.Sensitivity))
        {
            problems.Add($"{full}: its tag must be public, internal or confidential.");
            return edit;
        }

        var isTagged = each.Tagged.Contains(detail.Column);
        var label = OntologySensitivity.Of(name, now);
        if (label == Sensitivity.Confidential)
        {
            // What NeuRail tags itself needs no edit; one a person made stays.
            return isTagged && was?.Label != Sensitivity.Confidential ? edit : edit with { Label = label };
        }

        var before = was?.Label ?? (isTagged ? Sensitivity.Confidential : OntologySensitivity.Of(detail.Generated, detail.Found));
        if (stated is null && before != Sensitivity.Confidential)
        {
            // Nothing is said of it any more, so NeuRail's own tag counts again.
            return edit;
        }

        // Also one that isn't tagged now needs a reason: it holds against what NeuRail finds later.
        if (Reason(now) is not { } reason)
        {
            unreasoned.Add(full);
            return edit;
        }

        if (label < before || was?.Label is null)
        {
            lowered.Add(($"{each.Structure.Name}.{detail.Column} {Lower(before)} → {Lower(label)}", reason));
        }

        return edit with { Label = label, From = was?.From ?? before, Reason = reason };
    }

    private static List<Detail> Details(OntologyDocument draft, string thing, MergeObject each)
    {
        var details = each.Structure.Columns.Zip(draft.Classes[thing].Slots, (column, slot) => (Column: column.Name, Slot: slot, Found: draft.SlotOf(thing, slot)!, IsGone: false))
            .DistinctBy(detail => detail.Column).ToList();
        var known = details.Select(detail => detail.Column).ToHashSet(StringComparer.Ordinal);
        details.AddRange(each.Edits.Columns.Where(edit => !known.Contains(edit.Key)).OrderBy(edit => edit.Key, StringComparer.Ordinal)
            .Select(edit => (edit.Key, OntologyDraftBuilder.SlotName(edit.Key), new OntologySlot { Range = edit.Value.Kind }, true)));
        var names = Named(details, detail => each.Edits.Columns.GetValueOrDefault(detail.Column)?.Name, detail => detail.Slot);
        return [.. details.Zip(names, (detail, name) => new Detail(
            detail.Column,
            detail.Slot,
            name,
            Reading(each.Tagged.Contains(detail.Column) ? detail.Found.WithAnnotation(OntologyAnnotations.Sensitivity, Lower(Sensitivity.Confidential)) : detail.Found, detail.Slot, detail.Column),
            detail.IsGone))];
    }

    // The names people gave, then NeuRail's, each once whatever its case.
    private static List<string> Named<T>(IReadOnlyList<T> items, Func<T, string?> given, Func<T, string> generated)
    {
        var (names, taken) = (new string[items.Count], new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        foreach (var i in Enumerable.Range(0, items.Count).OrderBy(i => given(items[i]) is null))
        {
            var wanted = given(items[i]) ?? generated(items[i]);
            names[i] = wanted;
            for (var n = 2; !taken.Add(names[i]); n++)
            {
                names[i] = string.Create(CultureInfo.InvariantCulture, $"{wanted}{n}");
            }
        }

        return [.. names];
    }

    /// <summary>A thing with what people said about its table or file.</summary>
    /// <param name="thing">The thing.</param>
    /// <param name="edits">What they said.</param>
    /// <returns>The thing with it.</returns>
    public static OntologyClass Edited(OntologyClass thing, SourceEdits edits)
    {
        thing = thing with { Aliases = edits.Aliases ?? [], Description = edits.Description };
        return edits.Status is null ? thing : thing.WithAnnotation(OntologyAnnotations.Status, Written(edits.Status));
    }

    /// <summary>A detail with what people said about its column.</summary>
    /// <param name="slot">The detail.</param>
    /// <param name="edit">What they said.</param>
    /// <returns>The detail with it.</returns>
    public static OntologySlot Edited(OntologySlot slot, ColumnEdit edit)
    {
        slot = slot with { Aliases = edit.Aliases ?? [], Description = edit.Description };
        slot = edit.Status is null ? slot : slot.WithAnnotation(OntologyAnnotations.Status, Written(edit.Status));
        slot = edit.Label is { } label ? slot.WithAnnotation(OntologyAnnotations.Sensitivity, Lower(label)) : slot;
        return edit.Label < Sensitivity.Confidential
            ? slot with
            {
                Annotations = slot.Annotations.SetItem(OntologyAnnotations.SensitivityOverride, OntologyValue.Map(OntologyMap.Of(
                    ("from", OntologyValue.Of(Lower(edit.From ?? Sensitivity.Confidential))), ("reason", OntologyValue.Of(edit.Reason ?? string.Empty))))),
            }
            : slot;
    }

    private static OntologySlot Edited(Detail detail, Dictionary<string, string> renamed, ColumnEdit? edit)
    {
        var slot = Reading(Linked(detail.Found, renamed), detail.Name, detail.Column);
        return edit is null ? slot : Edited(slot, edit);
    }

    // Several things can have a detail of one name: what they agree on is written once, the rest on each thing.
    private static OntologyDocument Build(OntologyDocument draft, IEnumerable<(string Name, OntologyClass Class, IEnumerable<(string Name, OntologySlot Slot)> Details)> things)
    {
        var all = things.Select(thing => (thing.Name, thing.Class, Details: thing.Details.ToList())).ToList();
        var shared = new Dictionary<string, OntologySlot>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var (name, slot) in all.SelectMany(thing => thing.Details))
        {
            if (shared.TryGetValue(name, out var known))
            {
                shared[name] = Common(known, slot);
            }
            else
            {
                shared[name] = slot;
                order.Add(name);
            }
        }

        return draft with
        {
            Slots = OntologyMap.Of(order.Select(name => (name, shared[name]))),
            Classes = OntologyMap.Of(all.Select(thing => (thing.Name, thing.Class with
            {
                Slots = [.. thing.Details.Select(detail => detail.Name)],
                SlotUsage = OntologyMap.Of(thing.Details.Where(detail => !detail.Slot.Equals(shared[detail.Name])).Select(detail => (detail.Name, Only(detail.Slot, shared[detail.Name])))),
            }))),
        };
    }

    private static OntologySlot Common(OntologySlot a, OntologySlot b) => new()
    {
        Description = a.Description == b.Description ? a.Description : null,
        Aliases = a.Aliases.SequenceEqual(b.Aliases, StringComparer.Ordinal) ? a.Aliases : [],
        Range = a.Range == b.Range ? a.Range : null,
        Identifier = a.Identifier == b.Identifier ? a.Identifier : null,
        Required = a.Required == b.Required ? a.Required : null,
        Annotations = OntologyMap.Of(a.Annotations.Where(pair => pair.Value.Equals(b.Annotations.Find(pair.Key))).Select(pair => (pair.Key, pair.Value))),
    };

    private static OntologySlot Only(OntologySlot slot, OntologySlot shared) => new()
    {
        Description = shared.Description is null ? slot.Description : null,
        Aliases = shared.Aliases.Count == 0 ? slot.Aliases : [],
        Range = shared.Range is null ? slot.Range : null,
        Identifier = shared.Identifier is null ? slot.Identifier : null,
        Required = shared.Required is null ? slot.Required : null,
        Annotations = OntologyMap.Of(slot.Annotations.Where(pair => !shared.Annotations.ContainsKey(pair.Key)).Select(pair => (pair.Key, pair.Value))),
    };

    private static bool Lives(OntologyClass thing, OntologyClass where) =>
        thing.Annotation(OntologyAnnotations.Source) == where.Annotation(OntologyAnnotations.Source) && thing.Annotation(OntologyAnnotations.Table) == where.Annotation(OntologyAnnotations.Table);

    // A detail says which column it reads as soon as its name doesn't.
    private static OntologySlot Reading(OntologySlot slot, string name, string column) =>
        OntologyNames.ColumnOf(name, slot) == column ? slot : slot.WithAnnotation(OntologyAnnotations.Column, column);

    private static OntologySlot Linked(OntologySlot slot, Dictionary<string, string> renamed) =>
        slot.Range is { } range && renamed.TryGetValue(range, out var name) ? slot with { Range = name } : slot;

    private static string? Range(OntologySlot slot) => slot.Range == "string" ? null : slot.Range;

    private static OntologyDocument Frame(OntologyDocument document) => document with { Classes = OntologyMap<OntologyClass>.Empty, Slots = OntologyMap<OntologySlot>.Empty };

    private static OntologyClass Rest(OntologyClass thing) => thing with
    {
        Description = null,
        Aliases = [],
        Slots = [],
        SlotUsage = OntologyMap<OntologySlot>.Empty,
        Annotations = Without(thing.Annotations, OntologyAnnotations.Status),
    };

    private static OntologySlot Rest(OntologySlot slot) => slot with
    {
        Description = null,
        Aliases = [],
        Range = null,
        Identifier = null,
        Required = null,
        Multivalued = slot.Multivalued == true ? true : null,
        Annotations = Without(slot.Annotations, OntologyAnnotations.Status, OntologyAnnotations.Column, OntologyAnnotations.Sensitivity, OntologyAnnotations.SensitivityOverride),
    };

    // In name order, since the order they are written in says nothing.
    private static OntologyMap<OntologyValue> Without(OntologyMap<OntologyValue> annotations, params string[] keys) =>
        OntologyMap.Of(annotations.Where(pair => !keys.Contains(pair.Key, StringComparer.Ordinal)).OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => (pair.Key, pair.Value)));

    // The name served may carry a number the edit doesn't, so an untouched one keeps its edit.
    private static string? Name(string now, string served, string generated, string? edit) => now == served ? edit : now == generated ? null : now;

    private static List<string>? Words(IReadOnlyList<string> words) => words.Count == 0 ? null : [.. words];

    private static string? Text(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    // A document knows drafts and confirmed parts; a detail a person turned off is a draft there.
    // What a person said stays while it is untouched: a link they confirmed is a plain detail, confirmed anyway, where the
    // table it points at isn't shown.
    private static string? Status(string? now, string? generated, string? said)
    {
        if (said is not null && IsConfirmed(now) == IsConfirmed(Written(said)))
        {
            return said;
        }

        var (isConfirmed, was) = (IsConfirmed(now), IsConfirmed(generated));
        return isConfirmed == was ? null : isConfirmed ? SourceEdits.Confirmed : SourceEdits.Hidden;
    }

    // As OntologyClass.IsConfirmed: what says nothing is confirmed.
    private static bool IsConfirmed(string? status) => status is null || string.Equals(status, OntologyAnnotations.Confirmed, StringComparison.OrdinalIgnoreCase);

    private static string Written(string status) => status == SourceEdits.Hidden ? OntologyAnnotations.Draft : OntologyAnnotations.Confirmed;

    private static string? Reason(OntologySlot slot) =>
        slot.Annotations.Find(OntologyAnnotations.SensitivityOverride)?.Entries.Find("reason")?.Text?.Trim() is { Length: > 0 and <= MaxReason } reason ? reason : null;

    private static string Lower(Sensitivity label) => label.ToString().ToLowerInvariant();

    private sealed record Thing(string Generated, string Name, OntologyClass Class, List<Detail> Details);

    /// <summary>One column's detail.</summary>
    /// <param name="Column">The column, as the source writes it.</param>
    /// <param name="Generated">What NeuRail calls it.</param>
    /// <param name="Name">What it is called with the edits.</param>
    /// <param name="Found">What NeuRail finds.</param>
    /// <param name="IsGone">Whether the source no longer has it.</param>
    private sealed record Detail(string Column, string Generated, string Name, OntologySlot Found, bool IsGone);
}
