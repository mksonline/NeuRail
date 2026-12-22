using System.Globalization;

namespace NeuRail.Core.Ontology.Serialization;

/// <summary>
/// Turns an <see cref="OntologyDocument"/> into one typed value tree that both writers walk, so YAML and JSON hold the
/// same values: known keys in LinkML's order, then kept keys in the order they were read. Absent and empty settings
/// are left out.
/// </summary>
internal static class OntologyTree
{
    public static OntologyValue From(OntologyDocument document)
    {
        var map = new Builder()
            .Text("id", document.Id)
            .Text("name", document.Name)
            .Text("description", document.Description)
            .Texts("imports", document.Imports)
            .Text("default_range", document.DefaultRange)
            .Map("classes", document.Classes, Class)
            .Map("slots", document.Slots, Slot)
            .Map("types", document.Types, Type)
            .Map("enums", document.Enums, Enum)
            .Extra(document.Extra);
        return map.Build();
    }

    private static OntologyValue Class(OntologyClass value) => new Builder()
        .Text("description", value.Description)
        .Texts("aliases", value.Aliases)
        .Text("is_a", value.IsA)
        .Texts("slots", value.Slots)
        .Map("slot_usage", value.SlotUsage, Slot)
        .Values("annotations", value.Annotations)
        .Extra(value.Extra)
        .Build();

    private static OntologyValue Slot(OntologySlot value) => new Builder()
        .Text("description", value.Description)
        .Text("title", value.Title)
        .Texts("aliases", value.Aliases)
        .Text("range", value.Range)
        .Boolean("identifier", value.Identifier)
        .Boolean("required", value.Required)
        .Boolean("multivalued", value.Multivalued)
        .Count("minimum_cardinality", value.MinimumCardinality)
        .Count("maximum_cardinality", value.MaximumCardinality)
        .Text("pattern", value.Pattern)
        .Values("annotations", value.Annotations)
        .Extra(value.Extra)
        .Build();

    private static OntologyValue Type(OntologyType value) => new Builder()
        .Text("description", value.Description)
        .Text("typeof", value.TypeOf)
        .Text("uri", value.Uri)
        .Text("pattern", value.Pattern)
        .Extra(value.Extra)
        .Build();

    private static OntologyValue Enum(OntologyEnum value) => new Builder()
        .Text("description", value.Description)
        .Map("permissible_values", value.PermissibleValues, PermissibleValue)
        .Extra(value.Extra)
        .Build();

    private static OntologyValue PermissibleValue(OntologyPermissibleValue value) => new Builder()
        .Text("description", value.Description)
        .Extra(value.Extra)
        .Build();

    private sealed class Builder
    {
        private readonly List<KeyValuePair<string, OntologyValue>> _entries = [];

        public Builder Text(string key, string? value) => value is null ? this : Add(key, OntologyValue.Of(value));

        public Builder Texts(string key, IReadOnlyList<string> values) => values.Count == 0 ? this : Add(key, OntologyValue.List(values.Select(OntologyValue.Of)));

        public Builder Boolean(string key, bool? value) => value is { } flag ? Add(key, OntologyValue.Of(flag)) : this;

        public Builder Count(string key, int? value) =>
            value is { } count ? Add(key, OntologyValue.Number(count.ToString(CultureInfo.InvariantCulture))) : this;

        public Builder Map<T>(string key, OntologyMap<T> values, Func<T, OntologyValue> convert) =>
            values.Count == 0 ? this : Add(key, OntologyValue.Map(new(values.Select(pair => new KeyValuePair<string, OntologyValue>(pair.Key, convert(pair.Value))))));

        public Builder Values(string key, OntologyMap<OntologyValue> values) => values.Count == 0 ? this : Add(key, OntologyValue.Map(values));

        public Builder Extra(OntologyMap<OntologyValue> extra)
        {
            foreach (var (key, value) in extra)
            {
                // A kept key never overwrites a known one written above it.
                if (_entries.TrueForAll(entry => entry.Key != key))
                {
                    _entries.Add(new(key, value));
                }
            }

            return this;
        }

        public OntologyValue Build() => OntologyValue.Map(new(_entries));

        private Builder Add(string key, OntologyValue value)
        {
            _entries.Add(new(key, value));
            return this;
        }
    }
}
