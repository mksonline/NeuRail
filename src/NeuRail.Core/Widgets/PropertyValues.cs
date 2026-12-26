using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Variables;

namespace NeuRail.Core.Widgets;

/// <summary>Converts widget property values to and from their JSON form in workflow files and descriptors.</summary>
internal static class PropertyValues
{
    /// <summary>Converts a property value to JSON.</summary>
    /// <param name="property">The property.</param>
    /// <param name="value">Its current value.</param>
    /// <returns>The JSON value, or <see langword="null"/> for a null value or an empty credential or file reference.</returns>
    public static JsonNode? ToJson(PropertyMetadata property, object? value) => value is null ? null : property.Kind switch
    {
        PropertyKind.String => JsonValue.Create((string)value),
        PropertyKind.Boolean => JsonValue.Create((bool)value),
        PropertyKind.Integer => value is long number ? JsonValue.Create(number) : JsonValue.Create((int)value),
        PropertyKind.Number => JsonValue.Create((double)value),
        PropertyKind.Enum => JsonValue.Create(WidgetMetadata.ToId(value.ToString()!)),
        PropertyKind.Credential => CredentialToJson((CredentialRef)value),
        PropertyKind.Assistant => ((AssistantRef)value).IsEmpty ? null : JsonValue.Create(((AssistantRef)value).Name),
        PropertyKind.Agent => ((AgentRef)value).IsEmpty ? null : JsonValue.Create(((AgentRef)value).Name),
        PropertyKind.Tool => ((ToolRef)value).IsEmpty ? null : JsonValue.Create(((ToolRef)value).Name),
        PropertyKind.Tools => ((IReadOnlyList<ToolRef>)value).Where(tool => !tool.IsEmpty).ToList() is { Count: > 0 } tools ? new JsonArray([.. tools.Select(tool => (JsonNode)tool.Name)]) : null,
        PropertyKind.File => FileToJson((FileRef)value),
        PropertyKind.Query => ((QueryText)value).IsEmpty ? null : JsonValue.Create(((QueryText)value).Text),
        PropertyKind.Overrides => ((IReadOnlyList<Override>)value) is { Count: > 0 } corrections ? new JsonArray([.. corrections.Select(correction => (JsonNode)correction.ToJson())]) : null,
        PropertyKind.Variables => ((IReadOnlyList<VariableRow>)value) is { Count: > 0 } rows ? new JsonArray([.. rows.Select(row => (JsonNode)row.ToJson())]) : null,
        _ => new JsonObject(((IEnumerable<KeyValuePair<string, string>>)value)
            .Select(pair => KeyValuePair.Create(pair.Key, (JsonNode?)JsonValue.Create(pair.Value)))),
    };

    /// <summary>Converts JSON to a value for a property.</summary>
    /// <param name="property">The property.</param>
    /// <param name="node">The JSON value; not <see langword="null"/>.</param>
    /// <param name="value">The converted value when the method returns <see langword="true"/>.</param>
    /// <returns><see langword="false"/> when the JSON has the wrong type for the property.</returns>
    public static bool TryFromJson(PropertyMetadata property, JsonNode node, out object? value)
    {
        value = null;
        switch (property.Kind)
        {
            case PropertyKind.String when TryGetString(node, out var text):
                value = text;
                return true;
            case PropertyKind.Boolean when node.GetValueKind() is JsonValueKind.True or JsonValueKind.False:
                value = node.GetValue<bool>();
                return true;
            case PropertyKind.Integer when TryGetWholeNumber(node, out var whole):
                return TryNarrow(property.ValueType, whole, out value);
            case PropertyKind.Number when TryGetNumber(node, out var number):
                value = number;
                return true;
            case PropertyKind.Enum when TryGetString(node, out var name) && TryParseEnum(property.ValueType, name, out var member):
                value = member;
                return true;
            case PropertyKind.Credential when TryGetString(node, out var credential):
                value = new CredentialRef(credential);
                return true;
            case PropertyKind.Assistant when TryGetString(node, out var assistant):
                value = new AssistantRef(assistant);
                return true;
            case PropertyKind.Agent when TryGetString(node, out var agent):
                value = new AgentRef(agent);
                return true;
            case PropertyKind.Tool when TryGetString(node, out var tool):
                value = new ToolRef(tool);
                return true;
            case PropertyKind.Tools when node is JsonArray names && TryGetTools(names, out var tools):
                value = tools;
                return true;
            case PropertyKind.Query when TryGetString(node, out var query):
                value = new QueryText(query);
                return true;
            case PropertyKind.File when node is JsonObject file && TryGetString(file["id"], out var id) && TryGetString(file["name"], out var fileName):
                value = new FileRef(id, fileName);
                return true;
            case PropertyKind.Dictionary when node is JsonObject pairs && TryGetStrings(pairs, out var dictionary):
                value = dictionary;
                return true;
            case PropertyKind.Overrides when node is JsonArray items && TryGetOverrides(items, out var corrections):
                value = corrections;
                return true;
            case PropertyKind.Variables when node is JsonArray { Count: <= VariableRow.MaxRows } list && VariableRow.ReadAll(list) is var rows && rows.Count == list.Count:
                value = rows;
                return true;
            default:
                return false;
        }
    }

    /// <summary>Describes the JSON a property expects, for issue messages.</summary>
    /// <param name="property">The property.</param>
    /// <returns>For example "a whole number" or "one of: friendly, veryFormal".</returns>
    public static string Describe(PropertyMetadata property) => property.Kind switch
    {
        PropertyKind.String => "text",
        PropertyKind.Boolean => "true or false",
        PropertyKind.Integer => "a whole number",
        PropertyKind.Number => "a number",
        PropertyKind.Enum => "one of: " + string.Join(", ", EnumNames(property.ValueType)),
        PropertyKind.Credential => "a credential name",
        PropertyKind.Assistant => "an assistant name",
        PropertyKind.Agent => "the name of an agent of the project",
        PropertyKind.Tool => "a tool name",
        PropertyKind.Tools => $"a list of at most {ToolRef.MaxPerWidget} tool names",
        PropertyKind.File => "a file reference such as { \"id\": \"…\", \"name\": \"sample.md\" }",
        PropertyKind.Query => "a query, as text",
        PropertyKind.Overrides => $"a list of at most {Override.MaxPerWidget} corrections, each with subject, kind, action (confirm, choose, edit, regenerate or reject) and basedOn",
        PropertyKind.Variables => $"a list of at most {VariableRow.MaxRows} rows, each with a name and, if wanted, type (text, longText, number or yesNo), from (here, run, project or workspace), required and value",
        _ => "an object of text values",
    };

    /// <summary>The JSON names of an enum's members, in declaration order.</summary>
    /// <param name="enumType">The enum type.</param>
    /// <returns>The camelCase member names.</returns>
    public static IReadOnlyList<string> EnumNames(Type enumType) => [.. Enum.GetNames(enumType).Select(WidgetMetadata.ToId)];

    private static JsonNode? CredentialToJson(CredentialRef credential) =>
        credential.IsEmpty ? null : JsonValue.Create(credential.Name);

    private static JsonNode? FileToJson(FileRef file) =>
        file.IsEmpty ? null : new JsonObject { ["id"] = file.Id, ["name"] = file.Name };

    private static bool TryGetString(JsonNode? node, out string text)
    {
        if (node is JsonValue value && value.GetValueKind() == JsonValueKind.String)
        {
            text = value.GetValue<string>();
            return true;
        }

        text = string.Empty;
        return false;
    }

    internal static bool TryGetNumber(JsonNode? node, out double number)
    {
        number = 0;
        if (node is not JsonValue value || value.GetValueKind() != JsonValueKind.Number)
        {
            return false;
        }

        // Values parsed from text convert freely; values created in code keep their CLR type.
        if (value.TryGetValue(out number))
        {
            return true;
        }

        if (value.TryGetValue<long>(out var whole))
        {
            number = whole;
            return true;
        }

        if (value.TryGetValue<int>(out var small))
        {
            number = small;
            return true;
        }

        return false;
    }

    private static bool TryGetWholeNumber(JsonNode node, out long whole)
    {
        whole = 0;
        if (node is not JsonValue value || value.GetValueKind() != JsonValueKind.Number)
        {
            return false;
        }

        if (value.TryGetValue(out whole))
        {
            return true;
        }

        if (value.TryGetValue<int>(out var small))
        {
            whole = small;
            return true;
        }

        return false;
    }

    private static bool TryNarrow(Type valueType, long whole, out object? value)
    {
        value = null;
        if (valueType == typeof(long))
        {
            value = whole;
            return true;
        }

        if (whole is < int.MinValue or > int.MaxValue)
        {
            return false;
        }

        value = (int)whole;
        return true;
    }

    private static bool TryParseEnum(Type enumType, string name, out object? member)
    {
        member = Enum.GetValues(enumType)
            .Cast<object>()
            .FirstOrDefault(candidate => string.Equals(WidgetMetadata.ToId(candidate.ToString()!), name, StringComparison.OrdinalIgnoreCase));
        return member is not null;
    }

    private static bool TryGetTools(JsonArray names, out IReadOnlyList<ToolRef> tools)
    {
        tools = [];
        if (names.Count > ToolRef.MaxPerWidget)
        {
            return false;
        }

        var read = new List<ToolRef>(names.Count);
        foreach (var item in names)
        {
            if (!TryGetString(item, out var name))
            {
                return false;
            }

            read.Add(new ToolRef(name));
        }

        tools = read;
        return true;
    }

    private static bool TryGetOverrides(JsonArray items, out IReadOnlyList<Override> corrections)
    {
        corrections = [];
        if (items.Count > Override.MaxPerWidget)
        {
            return false;
        }

        var read = new List<Override>(items.Count);
        foreach (var item in items)
        {
            if (!Override.TryFromJson(item, out var correction))
            {
                return false;
            }

            read.Add(correction!);
        }

        corrections = read;
        return true;
    }

    private static bool TryGetStrings(JsonObject pairs, out Dictionary<string, string> dictionary)
    {
        dictionary = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, node) in pairs)
        {
            if (!TryGetString(node, out var text))
            {
                return false;
            }

            dictionary[key] = text;
        }

        return true;
    }
}
