using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using NeuRail.Core.Data;
using NeuRail.Core.Model;
using NeuRail.Core.References;
using NeuRail.Core.Services;
using NeuRail.Core.Variables;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Descriptors;

/// <summary>
/// A widget type as the UI sees it, generated from the widget class: the browser renders the widget panel, node cards
/// and property editors from descriptors and never loads widget assemblies (<c>docs/ARCHITECTURE.md</c> §4).
/// </summary>
public sealed record WidgetDescriptor
{
    /// <summary>The stable type id, for example <c>flowchemy.llm-chat</c>.</summary>
    public required string TypeId { get; init; }

    /// <summary>The display name.</summary>
    public required string Name { get; init; }

    /// <summary>The widget panel category.</summary>
    public required string Category { get; init; }

    /// <summary>A Material icon name, if any.</summary>
    public string? Icon { get; init; }

    /// <summary>A one-sentence description, if any.</summary>
    public string? Description { get; init; }

    /// <summary>The widget version.</summary>
    public required int Version { get; init; }

    /// <summary>The words the widget is also found by (<see cref="WidgetAttribute.Keywords"/>, R4.18); empty for none.</summary>
    public IReadOnlyList<string> Keywords
    {
        get;

        // A descriptor written before keywords existed reads as having none, never as null.
        init => field = value ?? [];
    } = [];

    /// <summary>Who the widget panel offers the widget to (<see cref="WidgetAttribute.Audience"/>, R4.20).</summary>
    public WidgetAudience Audience { get; init; }

    /// <summary>
    /// The place of the widget's category in the panel (<see cref="WidgetCategories.OrderOf"/>, R4.20): lower comes
    /// first; categories that share a place are listed by name.
    /// </summary>
    public int CategoryOrder { get; init; }

    /// <summary>The input ports, in declaration order.</summary>
    public required IReadOnlyList<PortDescriptor> Inputs { get; init; }

    /// <summary>The output ports, in declaration order.</summary>
    public required IReadOnlyList<PortDescriptor> Outputs { get; init; }

    /// <summary>The configurable properties, in declaration order.</summary>
    public required IReadOnlyList<PropertyDescriptor> Properties { get; init; }

    /// <summary>The ways to set the widget up of which only one may be used (<see cref="OneOfAttribute"/>, R7.15); empty for none.</summary>
    public IReadOnlyList<PropertyChoice> OneOf { get; init; } = [];

    /// <summary>The external components the widget needs on the server, from its <see cref="RequiresAttribute"/>s (R1.54); empty when it needs none.</summary>
    public IReadOnlyList<RequirementDescriptor> Requirements { get; init; } = [];

    /// <summary>
    /// The id of the property that names the run variables the widget sets (<see cref="WidgetAttribute.VariablesProperty"/>,
    /// DEC-074), or <see langword="null"/> when it sets none. <see cref="VariableNames"/> reads them from a node.
    /// </summary>
    public string? VariablesProperty { get; init; }

    /// <summary>
    /// Whether each of those variables is also an output of the node (<see cref="WidgetAttribute.VariableOutputs"/>, R9.10).
    /// <see cref="OutputsOf"/> gives a node's outputs; <see cref="Outputs"/> has only the ones every node of the type has.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool VariableOutputs { get; init; }

    /// <summary>
    /// Whether the widget is a starter (DEC-074): it has no inputs and sets run variables, such as Start. Starters run
    /// first and declare the run's inputs.
    /// </summary>
    [JsonIgnore]
    public bool IsStarter => Inputs.Count == 0 && VariablesProperty is not null;

    /// <summary>
    /// The frame a node of this widget holds, when it is a <see cref="IFrameWidget"/> (DEC-074); otherwise
    /// <see langword="null"/>.
    /// </summary>
    public FrameDescriptor? Frame { get; init; }

    /// <summary>Whether the owner of a frame can call the widget (<see cref="IFrameHelperWidget"/>, DEC-145): its required input takes the task, its first output gives the answer.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsHelper { get; init; }

    /// <summary>
    /// What the widget does less in a draft run (<see cref="WidgetAttribute.DraftProfile"/>, DEC-089), or
    /// <see langword="null"/> when it runs the same in every mode.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DraftProfile { get; init; }

    /// <summary>Whether the widget publishes a result itself (<see cref="WidgetAttribute.PublishesResult"/>, DEC-160).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PublishesResult { get; init; }

    /// <summary>The names of the run variables a node of this widget sets, from its <see cref="VariablesProperty"/>.</summary>
    /// <param name="properties">The node's property values.</param>
    /// <returns>
    /// The names, trimmed, empty ones left out; none when the widget sets no variables. Of rows at most
    /// <see cref="VariableRow.MaxRows"/>: a file may hold any number, and Check reports the rest.
    /// </returns>
    public IEnumerable<string> VariableNames(JsonObject? properties)
    {
        if (VariablesProperty is null || properties?[VariablesProperty] is not { } value)
        {
            return [];
        }

        IEnumerable<string> names = value switch
        {
            JsonValue text when text.GetValueKind() == JsonValueKind.String => [text.GetValue<string>()],
            JsonObject pairs => pairs.Select(pair => pair.Key),
            JsonArray rows => rows.Take(VariableRow.MaxRows).Select(each => VariableRow.TryFromJson(each, out var row) ? row!.Name : string.Empty),
            _ => [],
        };
        return names.Select(name => name.Trim()).Where(name => name.Length > 0);
    }

    /// <summary>
    /// The outputs of one node: those of its type, then one per variable it sets when the type says so (R9.10). The editor,
    /// Check, import and the engine all ask here, so they see the same ports.
    /// </summary>
    /// <param name="properties">The node's property values.</param>
    /// <returns>The outputs. A variable whose id another one has already gets none; <c>$var:</c> still reads it.</returns>
    public IReadOnlyList<PortDescriptor> OutputsOf(JsonObject? properties)
    {
        if (!VariableOutputs)
        {
            return Outputs;
        }

        return
        [
            .. Outputs,
            .. VariableNames(properties).Take(VariableRow.MaxRows)
                .Select(name => (Id: OutputIdOf(name), Name: name))
                .Where(each => each.Id is not null && Outputs.All(port => port.Id != each.Id))
                .DistinctBy(each => each.Id, StringComparer.Ordinal)
                .Select(each => new PortDescriptor(each.Id!, each.Name, BuiltInDataTypes.Text.Id, false, false, $"The value of $var:{each.Name}.")),
        ];
    }

    /// <summary>
    /// The id of the output that carries a variable: the name in camelCase without its <c>_</c> (<c>Hire_year</c> is
    /// <c>hireYear</c>), and with <c>Variable</c> after it where the type has an output of that id.
    /// </summary>
    /// <param name="name">The variable's name.</param>
    /// <returns>The id, or <see langword="null"/> when the widget has no output per variable or the name isn't valid.</returns>
    public string? OutputIdOf(string name)
    {
        if (!VariableOutputs || !ReferenceNames.IsValid(name))
        {
            return null;
        }

        var joined = string.Concat(name.Split('_', StringSplitOptions.RemoveEmptyEntries).Select((part, i) => i == 0 ? part : char.ToUpperInvariant(part[0]) + part[1..]));
        var id = JsonNamingPolicy.CamelCase.ConvertName(joined.Length > 0 && char.IsAsciiLetter(joined[0]) ? joined : "v" + joined);
        return Outputs.Any(port => port.Id == id) ? id + "Variable" : id;
    }

    /// <summary>The rows of a node's variables property, when it keeps rows (<see cref="Editors.Variables"/>, R9.9).</summary>
    /// <param name="properties">The node's property values.</param>
    /// <returns>The rows with their places in the list; what can't be read is left out.</returns>
    public IReadOnlyList<(int Index, VariableRow Row)> VariableRows(JsonObject? properties) =>
        VariablesProperty is null || properties?[VariablesProperty] is not JsonArray rows
            ? []
            : [.. rows.Select((each, i) => (Index: i, Row: VariableRow.TryFromJson(each, out var row) ? row : null)).Where(each => each.Row is not null).Select(each => (each.Index, each.Row!))];

    /// <summary>The run inputs a node asks for before a run (R2.18, R9.9); none for a widget that isn't a starter.</summary>
    /// <param name="properties">The node's property values.</param>
    /// <returns>The inputs, in order; what can't be read is left out.</returns>
    public IReadOnlyList<RunInput> RunInputs(JsonObject? properties) => !IsStarter ? [] : properties?[VariablesProperty!] switch
    {
        JsonArray => [.. VariableRows(properties).Select(each => each.Row.AsRunInput()).OfType<RunInput>()],
        JsonObject lines => [.. lines.Select(line =>
            RunInput.TryParse(line.Key, line.Value is JsonValue text && text.GetValueKind() == JsonValueKind.String ? text.GetValue<string>() : null, out var input, out _) ? input : null)
            .OfType<RunInput>()],
        _ => [],
    };

    /// <summary>
    /// Every workspace tool a node of this widget names, whichever property names it (§7 of Iteration 7). The checks before
    /// a run, the lists of who uses a tool and the editor's confirmation all ask here, so none of them can miss one.
    /// </summary>
    /// <param name="properties">The node's property values; a property that isn't set counts with its default.</param>
    /// <returns>The tools, in the order the widget names them; names that are empty are left out.</returns>
    public IEnumerable<NamedTool> NamedTools(JsonObject? properties) => Properties
        .Where(property => property.Editor is Editors.Tool or Editors.Tools)
        .SelectMany(property => (properties?[property.Id] ?? property.Default) switch
        {
            JsonArray names => names.Select((name, i) => (property.Id, Path: $"{property.Id}[{i}]", Value: name)),
            var name => [(property.Id, Path: property.Id, Value: name)],
        })
        .Where(named => named.Value?.GetValueKind() == JsonValueKind.String)
        .Select(named => new NamedTool(named.Value!.GetValue<string>(), named.Id, named.Path))
        .Where(named => !string.IsNullOrWhiteSpace(named.Name));

    /// <summary>
    /// Every workspace tool a node of this widget may call: the ones its own properties name and the ones of each agent
    /// it names (DEC-172). An agent's tool is found at the property that names the agent.
    /// </summary>
    /// <param name="properties">The node's property values.</param>
    /// <param name="agents">The project's agents; none when <see langword="null"/>.</param>
    /// <returns>The tools; an agent the project doesn't have adds none.</returns>
    public IEnumerable<NamedTool> NamedTools(JsonObject? properties, IReadOnlyList<AgentDefinition>? agents) => NamedTools(properties)
        .Concat(NamedAgents(properties).SelectMany(named => (AgentDefinition.Find(agents, named.Name)?.Tools ?? [])
            .Where(tool => !string.IsNullOrWhiteSpace(tool))
            .Select(tool => new NamedTool(tool, named.PropertyId, named.PropertyId))));

    /// <summary>
    /// Every agent of the project a node of this widget names in a property (<see cref="Editors.Agent"/>). The checks
    /// before a run and the lists of who uses an assistant or a tool ask here.
    /// </summary>
    /// <param name="properties">The node's property values.</param>
    /// <returns>The agents' names with the property that names each; names that are empty are left out.</returns>
    public IEnumerable<NamedAgent> NamedAgents(JsonObject? properties) => Properties
        .Where(property => property.Editor == Editors.Agent)
        .Select(property => (property.Id, Value: properties?[property.Id]))
        .Where(named => named.Value?.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace(named.Value.GetValue<string>()))
        .Select(named => new NamedAgent(named.Value!.GetValue<string>().Trim(), named.Id));

    /// <summary>Describes a widget class.</summary>
    /// <typeparam name="TWidget">The widget class.</typeparam>
    /// <param name="dataTypes">The data types to map ports to; <see cref="DataTypeRegistry.Default"/> when <see langword="null"/>.</param>
    /// <returns>The descriptor.</returns>
    /// <exception cref="InvalidOperationException">The class breaks a widget rule, or a port's type has no data type.</exception>
    public static WidgetDescriptor Create<TWidget>(DataTypeRegistry? dataTypes = null)
        where TWidget : WidgetBase, new() => Create(typeof(TWidget), dataTypes);

    /// <summary>Describes a widget class.</summary>
    /// <param name="widgetType">A concrete class deriving from <see cref="WidgetBase"/> with a public parameterless constructor.</param>
    /// <param name="dataTypes">The data types to map ports to; <see cref="DataTypeRegistry.Default"/> when <see langword="null"/>.</param>
    /// <returns>The descriptor.</returns>
    /// <exception cref="InvalidOperationException">The class breaks a widget rule, or a port's type has no data type.</exception>
    public static WidgetDescriptor Create(Type widgetType, DataTypeRegistry? dataTypes = null)
    {
        ArgumentNullException.ThrowIfNull(widgetType);
        dataTypes ??= DataTypeRegistry.Default;
        var metadata = WidgetMetadata.For(widgetType);
        var prototype = metadata.CreateInstance();

        return new WidgetDescriptor
        {
            TypeId = metadata.Widget.Id,
            Name = metadata.Widget.Name,
            Category = metadata.Widget.Category,
            Icon = metadata.Widget.Icon,
            Description = metadata.Widget.Description,
            Version = metadata.Widget.Version,
            Keywords = SplitKeywords(metadata.Widget.Keywords),
            Audience = metadata.Widget.Audience,
            CategoryOrder = WidgetCategories.OrderOf(metadata.Widget.Category),
            Inputs = [.. metadata.Inputs.Select(port => Describe(widgetType, port, dataTypes))],
            Outputs = [.. metadata.Outputs.Select(port => Describe(widgetType, port, dataTypes))],
            Properties = [.. metadata.Properties.Select(property => property.Descriptor with { Default = PropertyValues.ToJson(property, property.Property.GetValue(prototype)) })],
            OneOf = metadata.Choices,
            Requirements = DescribeRequirements(widgetType),
            VariablesProperty = metadata.Widget.VariablesProperty is { } variables ? WidgetMetadata.ToId(variables) : null,
            VariableOutputs = metadata.Widget.VariableOutputs,
            Frame = DescribeFrame(metadata, prototype),
            IsHelper = prototype is IFrameHelperWidget,
            DraftProfile = metadata.Widget.DraftProfile,
            PublishesResult = metadata.Widget.PublishesResult,
        };
    }

    private static string[] SplitKeywords(string? keywords) =>
        keywords is null ? [] : [.. keywords.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase)];

    private static FrameDescriptor? DescribeFrame(WidgetMetadata metadata, WidgetBase prototype)
    {
        if (prototype is not IFrameWidget frame)
        {
            return null;
        }

        metadata.BindPorts(prototype);
        return new FrameDescriptor(frame.ItemOutput.Id, frame.ResultInput.Id) { CallsHelpers = prototype is ICallingFrameWidget };
    }

    private static RequirementDescriptor[] DescribeRequirements(Type widgetType) =>
    [
        .. widgetType.GetCustomAttributes<RequiresAttribute>(inherit: false).Select(requires =>
            IsComponentId(requires.Component)
                ? new RequirementDescriptor(requires.Component, requires.MinVersion, requires.Purpose, requires.Alternative, requires.Optional)
                : throw WidgetMetadata.Invalid(widgetType, $"[Requires(\"{requires.Component}\")] needs a component id of lower-case letters, digits and hyphens")),
    ];

    private static bool IsComponentId(string? id) =>
        id is { Length: > 0 and <= 40 } && char.IsAsciiLetterLower(id[0]) && id.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character == '-');

    private static PortDescriptor Describe(Type widgetType, PortMetadata port, DataTypeRegistry dataTypes)
    {
        var dataType = dataTypes.Find(port.ValueType)
            ?? throw WidgetMetadata.Invalid(widgetType, $"port {port.Property.Name} carries {port.ValueType.Name}, which has no registered data type");
        return new PortDescriptor(port.Id, port.Label, dataType.Id, port.Required, port.Multiple, port.Description) { Branch = port.Branch };
    }
}
