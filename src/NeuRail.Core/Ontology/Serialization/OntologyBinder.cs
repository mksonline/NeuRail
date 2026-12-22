using System.Globalization;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Ontology.Serialization;

/// <summary>
/// Turns a <see cref="Node"/> tree into an <see cref="OntologyDocument"/>, typing each value by its LinkML key rather
/// than by how YAML guessed it (so <c>0.97</c> under an annotation stays text, and <c>yes</c> under <c>required</c> is
/// true). Reports layer-1 problems (FCH70xx) and records where every part was written.
/// </summary>
internal sealed class OntologyBinder
{
    private static readonly HashSet<string> TrueWords = new(StringComparer.OrdinalIgnoreCase) { "true", "yes", "on" };
    private static readonly HashSet<string> FalseWords = new(StringComparer.OrdinalIgnoreCase) { "false", "no", "off" };

    private readonly List<ValidationIssue> _issues;
    private readonly Dictionary<string, OntologySpan> _values = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OntologySpan> _keys = new(StringComparer.Ordinal);

    private OntologyBinder(List<ValidationIssue> issues) => _issues = issues;

    /// <summary>Binds a document.</summary>
    /// <param name="root">The tree's root.</param>
    /// <param name="issues">Receives the problems found.</param>
    /// <returns>The document (or <see langword="null"/> when the root isn't a mapping) and the positions.</returns>
    public static (OntologyDocument? Document, OntologyPositions Positions) Bind(Node root, List<ValidationIssue> issues)
    {
        var binder = new OntologyBinder(issues);
        if (root is not MappingNode map)
        {
            issues.Add(ValidationIssue.Error(IssueCodes.OntologyNotAMapping, "The ontology must be a mapping of keys, such as name: and classes:.", "Start with name: and classes:.")
                with
            { Line = root.Span.Line, Column = root.Span.Column });
            return (null, binder.Positions());
        }

        var document = binder.Document(map);
        if (document.Classes.Count > OntologyLimits.MaxClasses)
        {
            binder.Issue(ValidationIssue.Error(IssueCodes.OntologyTooLarge, $"The ontology has {document.Classes.Count:N0} classes; keep it to {OntologyLimits.MaxClasses:N0}.", "Split it into several ontologies and import them."), "classes");
        }

        if (document.Slots.Count > OntologyLimits.MaxSlots)
        {
            binder.Issue(ValidationIssue.Error(IssueCodes.OntologyTooLarge, $"The ontology has {document.Slots.Count:N0} slots; keep it to {OntologyLimits.MaxSlots:N0}.", "Split it into several ontologies and import them."), "slots");
        }

        return (document, binder.Positions());
    }

    private OntologyPositions Positions() => new(_values, _keys);

    private OntologyDocument Document(MappingNode map)
    {
        var document = OntologyDocument.Empty;
        var extra = new List<KeyValuePair<string, OntologyValue>>();
        foreach (var (name, value, path) in Entries(map, string.Empty))
        {
            document = name switch
            {
                "id" => document with { Id = Text(value, path) },
                "name" => document with { Name = Text(value, path) },
                "description" => document with { Description = Text(value, path) },
                "imports" => document with { Imports = Texts(value, path) },
                "default_range" => document with { DefaultRange = Text(value, path) },
                "classes" => document with { Classes = Definitions(value, path, Class) },
                "slots" => document with { Slots = Definitions(value, path, Slot) },
                "types" => document with { Types = Definitions(value, path, Type) },
                "enums" => document with { Enums = Definitions(value, path, Enum) },
                _ => Unsupported(document, name, value, path, extra),
            };
        }

        return document with { Extra = new(extra) };
    }

    private OntologyClass Class(MappingNode map, string path)
    {
        var result = new OntologyClass();
        var extra = new List<KeyValuePair<string, OntologyValue>>();
        foreach (var (name, value, at) in Entries(map, path))
        {
            result = name switch
            {
                "description" => result with { Description = Text(value, at) },
                "aliases" => result with { Aliases = Texts(value, at) },
                "is_a" => result with { IsA = Text(value, at) },
                "slots" => result with { Slots = Texts(value, at) },
                "slot_usage" => result with { SlotUsage = Definitions(value, at, Slot) },
                "annotations" => result with { Annotations = Annotations(value, at) },
                _ => Unsupported(result, name, value, at, extra),
            };
        }

        return result with { Extra = new(extra) };
    }

    private OntologySlot Slot(MappingNode map, string path)
    {
        var result = new OntologySlot();
        var extra = new List<KeyValuePair<string, OntologyValue>>();
        foreach (var (name, value, at) in Entries(map, path))
        {
            result = name switch
            {
                "description" => result with { Description = Text(value, at) },
                "title" => result with { Title = Text(value, at) },
                "aliases" => result with { Aliases = Texts(value, at) },
                "range" => result with { Range = Text(value, at) },
                "identifier" => result with { Identifier = Boolean(value, at) },
                "required" => result with { Required = Boolean(value, at) },
                "multivalued" => result with { Multivalued = Boolean(value, at) },
                "minimum_cardinality" => result with { MinimumCardinality = Count(value, at) },
                "maximum_cardinality" => result with { MaximumCardinality = Count(value, at) },
                "pattern" => result with { Pattern = Text(value, at) },
                "annotations" => result with { Annotations = Annotations(value, at) },
                _ => Unsupported(result, name, value, at, extra),
            };
        }

        return result with { Extra = new(extra) };
    }

    private OntologyType Type(MappingNode map, string path)
    {
        var result = new OntologyType();
        var extra = new List<KeyValuePair<string, OntologyValue>>();
        foreach (var (name, value, at) in Entries(map, path))
        {
            result = name switch
            {
                "description" => result with { Description = Text(value, at) },
                "typeof" => result with { TypeOf = Text(value, at) },
                "uri" => result with { Uri = Text(value, at) },
                "pattern" => result with { Pattern = Text(value, at) },
                _ => Unsupported(result, name, value, at, extra),
            };
        }

        return result with { Extra = new(extra) };
    }

    private OntologyEnum Enum(MappingNode map, string path)
    {
        var result = new OntologyEnum();
        var extra = new List<KeyValuePair<string, OntologyValue>>();
        foreach (var (name, value, at) in Entries(map, path))
        {
            result = name switch
            {
                "description" => result with { Description = Text(value, at) },
                "permissible_values" => result with { PermissibleValues = Definitions(value, at, PermissibleValue) },
                _ => Unsupported(result, name, value, at, extra),
            };
        }

        return result with { Extra = new(extra) };
    }

    private OntologyPermissibleValue PermissibleValue(MappingNode map, string path)
    {
        var result = new OntologyPermissibleValue();
        var extra = new List<KeyValuePair<string, OntologyValue>>();
        foreach (var (name, value, at) in Entries(map, path))
        {
            result = name == "description" ? result with { Description = Text(value, at) } : Unsupported(result, name, value, at, extra);
        }

        return result with { Extra = new(extra) };
    }

    private T Unsupported<T>(T result, string name, Node value, string path, List<KeyValuePair<string, OntologyValue>> extra)
    {
        Issue(ValidationIssue.Warning(IssueCodes.OntologyUnsupportedKey, $"NeuRail doesn't use the key \"{name}\"; it is kept as written.", "Leave it if another tool needs it."), path, key: true);
        extra.Add(new(name, Value(value, path)));
        return result;
    }

    // A mapping of named definitions; a definition written as nothing (name:) is empty.
    private OntologyMap<T> Definitions<T>(Node node, string path, Func<MappingNode, string, T> bind)
        where T : new()
    {
        if (node is ScalarNode { IsNull: true })
        {
            return OntologyMap<T>.Empty;
        }

        if (node is not MappingNode map)
        {
            WrongType(node, path, "a mapping of names");
            return OntologyMap<T>.Empty;
        }

        var items = new List<KeyValuePair<string, T>>();
        foreach (var (name, value, at) in Entries(map, path))
        {
            if (value is ScalarNode { IsNull: true })
            {
                items.Add(new(name, new T()));
            }
            else if (value is MappingNode definition)
            {
                items.Add(new(name, bind(definition, at)));
            }
            else
            {
                WrongType(value, at, "a mapping of keys, or {} when it has none");
                items.Add(new(name, new T()));
            }
        }

        return new(items);
    }

    private OntologyMap<OntologyValue> Annotations(Node node, string path)
    {
        if (node is ScalarNode { IsNull: true })
        {
            return OntologyMap<OntologyValue>.Empty;
        }

        if (node is not MappingNode map)
        {
            WrongType(node, path, "a mapping of annotations, such as { neurail.status: draft }");
            return OntologyMap<OntologyValue>.Empty;
        }

        // An annotation's scalar is always text: neurail.match: 0.97 is the text 0.97, so YAML and JSON agree.
        return new(Entries(map, path).Select(entry => new KeyValuePair<string, OntologyValue>(
            entry.Name,
            entry.Value is ScalarNode { IsNull: false } scalar ? OntologyValue.Of(scalar.Text) : Value(entry.Value, entry.Path))));
    }

    private IEnumerable<(string Name, Node Value, string Path)> Entries(MappingNode map, string path)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (key, value) in map.Entries)
        {
            var at = Join(path, key.Text);
            if (!seen.Add(key.Text))
            {
                _issues.Add(ValidationIssue.Error(
                        IssueCodes.OntologyDuplicateKey,
                        $"\"{key.Text}\" appears twice{(path.Length == 0 ? string.Empty : $" under {path}")}; only the first is kept.",
                        "Merge the two into one, or rename one.")
                    with
                { Path = at, Line = key.Span.Line, Column = key.Span.Column });
                continue;
            }

            _keys[at] = key.Span;
            _values[at] = value.Span;
            yield return (key.Text, value, at);
        }
    }

    private string? Text(Node node, string path)
    {
        if (node is ScalarNode scalar)
        {
            return scalar.IsNull ? null : scalar.Text;
        }

        WrongType(node, path, "text");
        return null;
    }

    private IReadOnlyList<string> Texts(Node node, string path)
    {
        if (node is ScalarNode { IsNull: true })
        {
            return [];
        }

        if (node is not SequenceNode list)
        {
            WrongType(node, path, "a list, such as [a, b]");
            return [];
        }

        var texts = new List<string>();
        for (var i = 0; i < list.Items.Count; i++)
        {
            var at = $"{path}[{i}]";
            _values[at] = list.Items[i].Span;
            if (list.Items[i] is ScalarNode { IsNull: false } scalar)
            {
                texts.Add(scalar.Text);
            }
            else
            {
                WrongType(list.Items[i], at, "a name");
            }
        }

        return texts;
    }

    private bool? Boolean(Node node, string path)
    {
        if (node is ScalarNode { IsNull: true })
        {
            return null;
        }

        if (node is ScalarNode scalar && scalar.Kind != ScalarKind.Number)
        {
            if (TrueWords.Contains(scalar.Text))
            {
                return true;
            }

            if (FalseWords.Contains(scalar.Text))
            {
                return false;
            }
        }

        WrongType(node, path, "true or false");
        return null;
    }

    private int? Count(Node node, string path)
    {
        if (node is ScalarNode { IsNull: true })
        {
            return null;
        }

        if (node is ScalarNode scalar && scalar.Kind is not ScalarKind.Boolean
            && int.TryParse(scalar.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var count))
        {
            return count;
        }

        WrongType(node, path, "a whole number of 0 or more");
        return null;
    }

    // A value under a key NeuRail doesn't type: a YAML plain scalar follows JSON's types, so both formats agree.
    private OntologyValue Value(Node node, string path)
    {
        switch (node)
        {
            case ScalarNode scalar:
                return scalar.Kind switch
                {
                    ScalarKind.Quoted => OntologyValue.Of(scalar.Text),
                    ScalarKind.Number => OntologyValue.Number(scalar.Text),
                    ScalarKind.Boolean => OntologyValue.Of(scalar.Text == "true"),
                    ScalarKind.Null => OntologyValue.Null,
                    _ when scalar.IsNull => OntologyValue.Null,
                    _ when scalar.Text is "true" or "True" or "TRUE" => OntologyValue.Of(true),
                    _ when scalar.Text is "false" or "False" or "FALSE" => OntologyValue.Of(false),
                    _ when OntologyValue.IsJsonNumber(scalar.Text) => OntologyValue.Number(scalar.Text),
                    _ => OntologyValue.Of(scalar.Text),
                };
            case SequenceNode list:
                {
                    var items = new List<OntologyValue>();
                    for (var i = 0; i < list.Items.Count; i++)
                    {
                        var at = $"{path}[{i}]";
                        _values[at] = list.Items[i].Span;
                        items.Add(Value(list.Items[i], at));
                    }

                    return OntologyValue.List(items);
                }

            default:
                var map = (MappingNode)node;
                return OntologyValue.Map(new(Entries(map, path).Select(entry => new KeyValuePair<string, OntologyValue>(entry.Name, Value(entry.Value, entry.Path)))));
        }
    }

    private void WrongType(Node node, string path, string expected)
    {
        var actual = node switch
        {
            SequenceNode => "a list",
            MappingNode => "a mapping",
            _ => "a single value",
        };
        _issues.Add(ValidationIssue.Error(IssueCodes.OntologyWrongType, $"{path} takes {expected}, not {actual}.", $"Write {expected} there.")
            with
        { Path = path, Line = node.Span.Line, Column = node.Span.Column });
    }

    private void Issue(ValidationIssue issue, string path, bool key = false)
    {
        var span = key && _keys.TryGetValue(path, out var keySpan) ? keySpan : _values.TryGetValue(path, out var valueSpan) ? valueSpan : (OntologySpan?)null;
        _issues.Add(issue with { Path = path, Line = span?.Line, Column = span?.Column });
    }

    internal static string Join(string path, string name) => path.Length == 0 ? name : $"{path}.{name}";
}
