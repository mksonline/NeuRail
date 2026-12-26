using System.Reflection;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Variables;

namespace NeuRail.Core.Widgets;

/// <summary>One configurable property of a widget class.</summary>
/// <param name="Id">The property id: the property name in camelCase.</param>
/// <param name="Property">The .NET property.</param>
/// <param name="Attribute">The property's <see cref="PropertyAttribute"/>.</param>
/// <param name="Kind">How the value is stored in JSON and edited.</param>
/// <param name="ValueType">The property's type without <see cref="Nullable{T}"/>.</param>
/// <param name="Editor">The editor key: the attribute's, or the one inferred from <paramref name="Kind"/>.</param>
internal sealed record PropertyMetadata(
    string Id, PropertyInfo Property, PropertyAttribute Attribute, PropertyKind Kind, Type ValueType, string Editor)
{
    /// <summary>What the browser and the shared rules see of the property, without its default, which needs a widget.</summary>
    public PropertyDescriptor Descriptor { get; init; } = new()
    {
        Id = Id,
        Label = Attribute.Label,
        Editor = Editor,
        ValueType = Kind.ToString().ToLowerInvariant(),
        Required = Attribute.Required,
        Group = Attribute.Group,
        Min = double.IsNaN(Attribute.Min) ? null : Attribute.Min,
        Max = double.IsNaN(Attribute.Max) ? null : Attribute.Max,
        MaxLength = Attribute.MaxLength > 0 ? Attribute.MaxLength : null,
        Extensions = Attribute.Extensions,
        Placeholder = Attribute.Placeholder,
        Description = Attribute.Description,
        Options = Kind == PropertyKind.Enum ? PropertyValues.EnumNames(ValueType) : null,
        SendsToServer = Attribute.SendsToServer,
        TargetHostProperty = Attribute.TargetHostProperty is { } target ? WidgetMetadata.ToId(target) : null,
    };

    /// <summary>Checks a property and describes it.</summary>
    /// <param name="widgetType">The widget class.</param>
    /// <param name="property">The property.</param>
    /// <param name="attribute">Its <see cref="PropertyAttribute"/>.</param>
    /// <returns>The property's metadata.</returns>
    /// <exception cref="InvalidOperationException">The property has no public getter and setter, or an unsupported type.</exception>
    public static PropertyMetadata Create(Type widgetType, PropertyInfo property, PropertyAttribute attribute)
    {
        if (property.GetGetMethod() is null || property.GetSetMethod() is null)
        {
            throw WidgetMetadata.Invalid(widgetType, $"property {property.Name} needs a public getter and setter");
        }

        var valueType = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        var kind = KindOf(valueType)
            ?? throw WidgetMetadata.Invalid(widgetType, $"property {property.Name} has the unsupported type {property.PropertyType.Name}");
        if (attribute.Editor is Editors.Expression or Editors.Store or Editors.Ontology or Editors.Path or Editors.Table or Editors.Sheet or Editors.Role && kind != PropertyKind.String)
        {
            throw WidgetMetadata.Invalid(widgetType, $"property {property.Name} uses the {attribute.Editor} editor, which needs a string property");
        }

        if (attribute.Editor is Editors.RoleDials or Editors.Versions && kind != PropertyKind.Dictionary)
        {
            throw WidgetMetadata.Invalid(widgetType, $"property {property.Name} uses the {attribute.Editor} editor, which needs a key/value property");
        }

        if (attribute.Editor == Editors.Overrides ? kind != PropertyKind.Overrides : kind == PropertyKind.Overrides && attribute.Editor is not null)
        {
            throw WidgetMetadata.Invalid(widgetType, $"property {property.Name} needs both the {Editors.Overrides} editor and the type IReadOnlyList<Override>");
        }

        if (attribute.Editor is not null && attribute.Editor != EditorFor(kind) && (kind == PropertyKind.Variables || attribute.Editor == Editors.Variables))
        {
            throw WidgetMetadata.Invalid(widgetType, $"property {property.Name} needs both the {Editors.Variables} editor and the type IReadOnlyList<VariableRow>");
        }

        // The checks of a tool go by the editor (WidgetDescriptor.NamedTools), so another editor would hide it from them.
        if (attribute.Editor is not null && attribute.Editor != EditorFor(kind)
            && (kind is PropertyKind.Tool or PropertyKind.Tools || attribute.Editor == Editors.Tools))
        {
            throw WidgetMetadata.Invalid(widgetType, $"property {property.Name} needs the {Editors.Tool} editor with the type ToolRef, or the {Editors.Tools} editor with IReadOnlyList<ToolRef>");
        }

        if ((attribute.MaxLength != 0 && kind is not (PropertyKind.String or PropertyKind.Query)) || attribute.MaxLength < 0)
        {
            throw WidgetMetadata.Invalid(widgetType, $"property {property.Name} has a MaxLength, which needs a string property and a positive number");
        }

        if (attribute.Extensions is { } extensions
            && (kind != PropertyKind.String || extensions.Length == 0 || extensions.Any(each => each.Length < 2 || each[0] != '.' || each != each.ToLowerInvariant())))
        {
            throw WidgetMetadata.Invalid(widgetType, $"property {property.Name} has Extensions, which needs a string property and endings such as \".docx\" in lower case");
        }

        if (attribute.SendsToServer && kind != PropertyKind.String)
        {
            throw WidgetMetadata.Invalid(widgetType, $"property {property.Name} is marked SendsToServer, which needs a string property");
        }

        if (attribute.TargetHostProperty is not null && !attribute.SendsToServer)
        {
            throw WidgetMetadata.Invalid(widgetType, $"property {property.Name} names a TargetHostProperty, which needs SendsToServer");
        }

        return new PropertyMetadata(WidgetMetadata.ToId(property.Name), property, attribute, kind, valueType, attribute.Editor ?? EditorFor(kind));
    }

    private static PropertyKind? KindOf(Type type) => type switch
    {
        _ when type == typeof(string) => PropertyKind.String,
        _ when type == typeof(int) || type == typeof(long) => PropertyKind.Integer,
        _ when type == typeof(double) => PropertyKind.Number,
        _ when type == typeof(bool) => PropertyKind.Boolean,
        _ when type.IsEnum => PropertyKind.Enum,
        _ when type == typeof(CredentialRef) => PropertyKind.Credential,
        _ when type == typeof(AssistantRef) => PropertyKind.Assistant,
        _ when type == typeof(AgentRef) => PropertyKind.Agent,
        _ when type == typeof(ToolRef) => PropertyKind.Tool,
        _ when type == typeof(IReadOnlyList<ToolRef>) => PropertyKind.Tools,
        _ when type == typeof(FileRef) => PropertyKind.File,
        _ when type == typeof(QueryText) => PropertyKind.Query,
        _ when type == typeof(Dictionary<string, string>)
            || type == typeof(IDictionary<string, string>)
            || type == typeof(IReadOnlyDictionary<string, string>) => PropertyKind.Dictionary,
        _ when type == typeof(IReadOnlyList<Override>) => PropertyKind.Overrides,
        _ when type == typeof(IReadOnlyList<VariableRow>) => PropertyKind.Variables,
        _ => null,
    };

    private static string EditorFor(PropertyKind kind) => kind switch
    {
        PropertyKind.String => Editors.Text,
        PropertyKind.Integer or PropertyKind.Number => Editors.Number,
        PropertyKind.Boolean => Editors.Toggle,
        PropertyKind.Enum => Editors.Select,
        PropertyKind.Credential => Editors.Credential,
        PropertyKind.Assistant => Editors.Assistant,
        PropertyKind.Agent => Editors.Agent,
        PropertyKind.Tool => Editors.Tool,
        PropertyKind.Tools => Editors.Tools,
        PropertyKind.File => Editors.File,
        PropertyKind.Query => Editors.Query,
        PropertyKind.Overrides => Editors.Overrides,
        PropertyKind.Variables => Editors.Variables,
        _ => Editors.KeyValue,
    };
}

/// <summary>How a widget property's value is stored in JSON and edited.</summary>
internal enum PropertyKind
{
    /// <summary>A <see cref="string"/>.</summary>
    String,

    /// <summary>An <see cref="int"/> or <see cref="long"/>.</summary>
    Integer,

    /// <summary>A <see cref="double"/>.</summary>
    Number,

    /// <summary>A <see cref="bool"/>.</summary>
    Boolean,

    /// <summary>An enum, stored as its member name in camelCase.</summary>
    Enum,

    /// <summary>A <see cref="CredentialRef"/>, stored as the credential name.</summary>
    Credential,

    /// <summary>An <see cref="AssistantRef"/>.</summary>
    Assistant,

    /// <summary>An <see cref="AgentRef"/>, stored as the agent's name.</summary>
    Agent,

    /// <summary>A <see cref="ToolRef"/>, stored as the tool name.</summary>
    Tool,

    /// <summary>A list of <see cref="ToolRef"/>, stored as an array of tool names (R7.6).</summary>
    Tools,

    /// <summary>A <see cref="FileRef"/>, stored as <c>{ "id": …, "name": … }</c>.</summary>
    File,

    /// <summary>A <see cref="QueryText"/>, stored as its text.</summary>
    Query,

    /// <summary>A dictionary of strings, stored as an object of string values.</summary>
    Dictionary,

    /// <summary>The user's corrections (<see cref="Override"/>), stored as an array of objects (DEC-093).</summary>
    Overrides,

    /// <summary>Rows of variables (<see cref="VariableRow"/>), stored as an array of objects (R9.9).</summary>
    Variables,
}
