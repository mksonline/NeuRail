using System.Globalization;
using System.Text;
using NeuRail.Core.Ontology;

namespace NeuRail.Infrastructure.Ontologies;

/// <summary>A table or sheet an introspector found.</summary>
/// <param name="Table">Its name as the source writes it, such as <c>dbo.orders</c> or <c>sales.csv</c>.</param>
/// <param name="Columns">Its columns in order.</param>
internal sealed record DraftTable(string Table, IReadOnlyList<DraftColumn> Columns);

/// <summary>A column an introspector found.</summary>
/// <param name="Name">The column's name.</param>
/// <param name="Range">Its LinkML type, such as <c>integer</c>; <see langword="null"/> for text.</param>
/// <param name="Identifier">Whether it is the table's one-column primary key.</param>
/// <param name="Required">Whether it can't be empty.</param>
internal sealed record DraftColumn(string Name, string? Range = null, bool Identifier = false, bool Required = false);

/// <summary>A foreign key an introspector found: a column of one table that points at another table.</summary>
/// <param name="Table">The table holding the key.</param>
/// <param name="Column">The key's column.</param>
/// <param name="Target">The table it points at.</param>
internal sealed record DraftLink(string Table, string Column, string Target);

/// <summary>
/// Turns what the introspectors found into a draft ontology (spec §5.3): one thing per table, PascalCase and singular
/// (<c>customers</c> → <c>Customer</c>), one detail per column, and one link per foreign key, all marked
/// <c>neurail.status: draft</c> with their <c>neurail.source</c>, <c>neurail.table</c> and <c>neurail.column</c>. A
/// detail is shared between things when its definition is the same; otherwise it is named after its thing
/// (<c>invoice_id</c>). Starting from an earlier baseline, the things of the sources read again are replaced and the
/// others kept.
/// </summary>
internal sealed class OntologyDraftBuilder
{
    private readonly Dictionary<string, OntologyClass> _classes = new(StringComparer.Ordinal);
    private readonly List<string> _order = [];
    private readonly Dictionary<string, OntologySlot> _slots = new(StringComparer.Ordinal);
    private readonly List<string> _slotOrder = [];

    /// <summary>Starts from an earlier baseline, dropping the things of the sources about to be read again.</summary>
    /// <param name="baseline">The earlier suggested baseline, or <see langword="null"/>.</param>
    /// <param name="sources">The sources about to be read.</param>
    public OntologyDraftBuilder(OntologyDocument? baseline = null, IEnumerable<string>? sources = null)
    {
        if (baseline is null)
        {
            return;
        }

        var refreshed = new HashSet<string>(sources ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (var (name, thing) in baseline.Classes)
        {
            if (!refreshed.Contains(thing.Annotation(OntologyAnnotations.Source) ?? string.Empty))
            {
                AddClass(name, thing);
            }
        }

        foreach (var (name, slot) in baseline.Slots)
        {
            if (_classes.Values.Any(thing => thing.Slots.Contains(name, StringComparer.Ordinal)))
            {
                _slots[name] = slot;
                _slotOrder.Add(name);
            }
        }
    }

    /// <summary>Adds what one source holds.</summary>
    /// <param name="source">The source, as <c>neurail.source</c> names it: a credential's name or <c>$store:Name</c>.</param>
    /// <param name="tables">Its tables or sheets.</param>
    /// <param name="links">Its foreign keys.</param>
    public void Add(string source, IReadOnlyList<DraftTable> tables, IReadOnlyList<DraftLink> links)
    {
        ArgumentNullException.ThrowIfNull(tables);
        ArgumentNullException.ThrowIfNull(links);
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var table in tables.Take(OntologyLimits.MaxClasses - _classes.Count))
        {
            names[table.Table] = Unique(ClassName(table.Table), _classes.ContainsKey);
            _classes[names[table.Table]] = new OntologyClass();
            _order.Add(names[table.Table]);
        }

        foreach (var table in tables.Where(table => names.ContainsKey(table.Table)))
        {
            var thing = names[table.Table];
            var keys = links.Where(link => string.Equals(link.Table, table.Table, StringComparison.OrdinalIgnoreCase)).ToList();
            var slots = new List<string>();
            foreach (var column in table.Columns)
            {
                if (keys.FirstOrDefault(key => string.Equals(key.Column, column.Name, StringComparison.OrdinalIgnoreCase)) is { } key
                    && names.TryGetValue(key.Target, out var target))
                {
                    var link = new OntologySlot
                    {
                        Range = target,
                        Required = column.Required ? true : null,
                        Annotations = OntologyMap.Of(
                            (OntologyAnnotations.Column, OntologyValue.Of(column.Name)),
                            (OntologyAnnotations.Status, OntologyValue.Of(OntologyAnnotations.Draft))),
                    };
                    slots.Add(Slot(target == thing ? SelfLinkName(column.Name, target) : LinkName(column.Name, target), thing, link, slots));
                }
                else
                {
                    var name = SlotName(column.Name);
                    var detail = new OntologySlot
                    {
                        Range = column.Range,
                        Identifier = column.Identifier ? true : null,
                        Required = column.Required && !column.Identifier ? true : null,
                        Annotations = name == column.Name ? OntologyMap<OntologyValue>.Empty : OntologyMap.Of((OntologyAnnotations.Column, OntologyValue.Of(column.Name))),
                    };
                    slots.Add(Slot(name, thing, detail, slots));
                }

                if (_slots.Count >= OntologyLimits.MaxSlots)
                {
                    break;
                }
            }

            _classes[thing] = new OntologyClass
            {
                Slots = slots,
                Annotations = OntologyMap.Of(
                    (OntologyAnnotations.Source, OntologyValue.Of(source)),
                    (OntologyAnnotations.Table, OntologyValue.Of(table.Table)),
                    (OntologyAnnotations.Status, OntologyValue.Of(OntologyAnnotations.Draft))),
            };
        }
    }

    /// <summary>Builds the draft.</summary>
    /// <param name="name">The ontology's name.</param>
    /// <returns>The draft, with the things and details in the order found.</returns>
    public OntologyDocument Build(string name) => new()
    {
        Id = "https://neurail.local/onto/" + Uri.EscapeDataString(name),
        Name = name,
        Imports = ["linkml:types"],
        Classes = OntologyMap.Of(_order.Select(each => (each, _classes[each]))),
        Slots = OntologyMap.Of(_slotOrder.Select(each => (each, _slots[each]))),
    };

    private void AddClass(string name, OntologyClass thing)
    {
        _classes[name] = thing;
        _order.Add(name);
    }

    // The slot's name: the wanted name when it is free or holds the same definition, else named after the thing. A detail
    // that had its column's name says its column then, or the column's label would be looked for under the new name.
    private string Slot(string wanted, string thing, OntologySlot slot, List<string> taken)
    {
        bool Fits(string name) => !taken.Contains(name, StringComparer.Ordinal) && (!_slots.TryGetValue(name, out var existing) || existing.Equals(slot));
        var name = wanted;
        if (!Fits(wanted))
        {
            slot = slot.Annotation(OntologyAnnotations.Column) is null
                ? slot with { Annotations = OntologyMap.Of((OntologyAnnotations.Column, OntologyValue.Of(wanted))) }
                : slot;
            name = Unique($"{Snake(thing)}_{wanted}", candidate => !Fits(candidate));
        }

        if (!_slots.ContainsKey(name))
        {
            _slots[name] = slot;
            _slotOrder.Add(name);
        }

        return name;
    }

    private static string Unique(string name, Func<string, bool> taken)
    {
        var candidate = name;
        for (var i = 2; taken(candidate); i++)
        {
            candidate = name + i.ToString(CultureInfo.InvariantCulture);
        }

        return candidate;
    }

    // customer_id → customer; a column without _id is named after the thing it points at.
    private static string LinkName(string column, string target)
    {
        var name = SlotName(column);
        return name.EndsWith("_id", StringComparison.OrdinalIgnoreCase) && name.Length > 3 ? name[..^3] : Snake(target);
    }

    // A key to its own table is named after its column, since the table's name says nothing: MgrID, mgr_id → mgr.
    private static string SelfLinkName(string column, string target)
    {
        var name = Snake(SlotName(column));
        name = (name.EndsWith("_id", StringComparison.Ordinal) ? name[..^3] : name).TrimEnd('_');
        return name.Length == 0 || name == "id" ? Snake(target) : name;
    }

    /// <summary>A slot name from a column: letters, digits and underscores.</summary>
    internal static string SlotName(string column)
    {
        var name = new StringBuilder();
        foreach (var c in column.Trim())
        {
            name.Append(char.IsLetterOrDigit(c) ? c : '_');
        }

        var text = name.ToString().Trim('_');
        return text.Length == 0 ? "column" : char.IsDigit(text[0]) ? "c" + text : text[..Math.Min(text.Length, OntologyLimits.MaxNameLength)];
    }

    /// <summary>A thing's name from a table: <c>dbo.order_items</c> → <c>OrderItem</c>; <c>sales.csv</c> → <c>Sale</c>.</summary>
    internal static string ClassName(string table)
    {
        var bare = table.Split('.', '/', '#').Where(part => part.Length > 0).ToList() switch
        {
            [] => "Thing",
            [var only] => only,
            var parts when IsFileExtension(parts[^1]) => parts[^2],
            var parts => parts[^1],
        };
        var words = bare.Split(['_', '-', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(word => new string([.. word.Where(char.IsLetterOrDigit)]))
            .Where(word => word.Length > 0)
            .ToList();
        if (words.Count == 0)
        {
            return "Thing";
        }

        words[^1] = Singular(words[^1]);
        var name = string.Concat(words.Select(word => char.ToUpperInvariant(word[0]) + word[1..]));
        return char.IsDigit(name[0]) ? "T" + name : name[..Math.Min(name.Length, OntologyLimits.MaxNameLength)];
    }

    private static bool IsFileExtension(string part) => part.ToLowerInvariant() is "csv" or "tsv" or "xlsx";

    private static string Singular(string word) => word switch
    {
        _ when word.Length > 3 && word.EndsWith("ies", StringComparison.OrdinalIgnoreCase) => word[..^3] + "y",
        _ when word.Length > 4 && (word.EndsWith("sses", StringComparison.OrdinalIgnoreCase) || word.EndsWith("xes", StringComparison.OrdinalIgnoreCase)
            || word.EndsWith("ches", StringComparison.OrdinalIgnoreCase) || word.EndsWith("shes", StringComparison.OrdinalIgnoreCase)) => word[..^2],
        _ when word.Length > 1 && word.EndsWith('s') && !word.EndsWith("ss", StringComparison.OrdinalIgnoreCase)
            && !word.EndsWith("us", StringComparison.OrdinalIgnoreCase) && !word.EndsWith("is", StringComparison.OrdinalIgnoreCase) => word[..^1],
        _ => word,
    };

    private static string Snake(string thing)
    {
        var name = new StringBuilder();
        for (var i = 0; i < thing.Length; i++)
        {
            if (i > 0 && char.IsUpper(thing[i]) && !char.IsUpper(thing[i - 1]))
            {
                name.Append('_');
            }

            name.Append(char.ToLowerInvariant(thing[i]));
        }

        return name.ToString();
    }
}
