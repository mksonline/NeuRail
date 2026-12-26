using System.Text.Json.Nodes;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Widgets;

namespace NeuRail.Web.Client.Tests.TestDoubles;

/// <summary>
/// Widget descriptors as the server sends them: the five built-in widgets as they describe themselves, and two test
/// widgets for what those don't have (a documents input, and fields for API keys, stores and expressions).
/// </summary>
public static class TestWidgets
{
    /// <summary>Text Input: a multi-line text, required.</summary>
    public static WidgetDescriptor TextInput { get; } = Widget("flowchemy.text-input", "Text Input", "Gather", "TextFields",
        inputs: [], outputs: [Port("text", "Text", "text")], properties: [Property("value", "Text", Editors.MultilineText, required: true)]);

    /// <summary>Document Loader: a file, required.</summary>
    public static WidgetDescriptor DocumentLoader { get; } = Widget("flowchemy.document-loader", "Document Loader", "Gather", "Description",
        inputs: [], outputs: [Port("documents", "Documents", "documents")], properties: [Property("file", "File", Editors.File, "file", required: true)]);

    /// <summary>Prompt Template: an optional input that takes several links, a template and advanced variables.</summary>
    public static WidgetDescriptor PromptTemplate { get; } = Widget("flowchemy.prompt-template", "Prompt Template", "Think", "Notes",
        inputs: [Port("input", "Input", "text", required: false, multiple: true)],
        outputs: [Port("prompt", "Prompt", "text")],
        properties:
        [
            Property("template", "Template", Editors.MultilineText, required: true),
            Property("variables", "Variables", Editors.KeyValue, "dictionary", group: PropertyGroup.Advanced, defaultValue: new JsonObject(),
                description: "Values for {name} placeholders other than {input}."),
        ]);

    /// <summary>LLM Chat: a prompt input, a credential and model, and advanced settings.</summary>
    public static WidgetDescriptor LlmChat { get; } = Widget("flowchemy.llm-chat", "LLM Chat", "Think", "SmartToy",
        inputs: [Port("prompt", "Prompt", "text")],
        outputs: [Port("response", "Response", "text")],
        properties:
        [
            Property("credential", "Connection", Editors.Credential, "credential", required: true),
            Property("model", "Model", Editors.Text, required: true),
            Property("systemPrompt", "System prompt", Editors.MultilineText, group: PropertyGroup.Advanced),
            Property("temperature", "Temperature", Editors.Number, "number", group: PropertyGroup.Advanced, defaultValue: 0.7, min: 0, max: 2),
            Property("maxOutputTokens", "Max output tokens", Editors.Number, "integer", group: PropertyGroup.Advanced, min: 1),
        ]);

    /// <summary>Text Output: a text input and a title.</summary>
    public static WidgetDescriptor TextOutput { get; } = Widget("flowchemy.text-output", "Text Output", "Shape", "Output",
        inputs: [Port("text", "Text", "text")], outputs: [], properties: [Property("title", "Title", Editors.Text)]);

    /// <summary>A test widget that takes documents only, so text can't be linked to it.</summary>
    public static WidgetDescriptor DocumentSink { get; } = Widget("test.document-sink", "Document Sink", "Testing", null,
        inputs: [Port("documents", "Documents", "documents", description: "The documents to keep.")], outputs: [], properties: []);

    /// <summary>A test widget with a header sent to a server, a store field, a path, an expression, a toggle and a choice.</summary>
    public static WidgetDescriptor Fields { get; } = Widget("test.fields", "Fields", "Testing", null,
        inputs: [],
        outputs: [Port("result", "Result", "text")],
        properties:
        [
            Property("authorization", "Authorization", Editors.Text, sendsToServer: true),
            Property("store", "Store", Editors.Store),
            Property("path", "Path", Editors.Text),
            Property("total", "Total", Editors.Expression),
            Property("enabled", "Enabled", Editors.Toggle, "boolean", defaultValue: true),
            Property("tone", "Tone", Editors.Select, "enum", defaultValue: "friendly", options: ["friendly", "veryFormal"]),
        ]);

    /// <summary>Every descriptor, in catalog order.</summary>
    /// <summary>A Brief-like widget: its text, then its earlier versions (R1.52). Not in <see cref="All"/>.</summary>
    public static WidgetDescriptor Brief { get; } = Widget("test.brief", "Brief", "Think", null,
        inputs: [],
        outputs: [Port("prompt", "Prompt", "text")],
        properties:
        [
            Property("brief", "Brief", Editors.MultilineText, required: true),
            Property("versions", "Versions", Editors.Versions, "dictionary", group: PropertyGroup.Advanced),
        ]);

    /// <summary>A widget with an assistant, a role and its dials (R1.36, R1.37). Not in <see cref="All"/>.</summary>
    public static WidgetDescriptor Assisted { get; } = Widget("test.assisted", "Assisted", "Think", null,
        inputs: [],
        outputs: [Port("response", "Response", "text")],
        properties:
        [
            Property("assistant", "Assistant", Editors.Assistant, "assistant"),
            Property("credential", "Connection", Editors.Credential, "credential"),
            Property("role", "Role", Editors.Role),
            Property("roleDials", "Role dials", Editors.RoleDials, "dictionary"),
        ]);

    /// <summary>A widget that names an agent of the project (R10.8). Not in <see cref="All"/>.</summary>
    public static WidgetDescriptor Agented { get; } = Widget("test.agented", "Agented", "Think", null,
        inputs: [Port("prompt", "Prompt", "text", required: false)],
        outputs: [Port("response", "Response", "text")],
        properties: [Property("agent", "Agent", Editors.Agent, "agent", required: true)]);

    public static WidgetDescriptor RunTool { get; } = Widget("flowchemy.run-tool", "Run Tool", "Steer", "Terminal",
        inputs: [Port("inputs", "Inputs", "text", required: false, multiple: true)],
        outputs: [Port("result", "Result", "text")],
        properties: [Property("tool", "Tool", Editors.Tool, "tool", required: true), Property("output", "Output", Editors.Text)]);

    /// <summary>Agent (R7.5) with its list of tools. Not in <see cref="All"/>.</summary>
    public static WidgetDescriptor Agent { get; } = Widget("flowchemy.agent", "Agent", "Think", "SupportAgent",
        inputs: [Port("question", "Question", "text")],
        outputs: [Port("answer", "Answer", "text")],
        properties: [Property("tools", "Tools", Editors.Tools, "tools")]) with
    { IsHelper = true };

    /// <summary>The Hub (DEC-173): no input is required, it names what is linked and answers its Brief. A lead's helper. Not in <see cref="All"/>.</summary>
    public static WidgetDescriptor Hub { get; } = Widget("flowchemy.hub", "Hub", "Think", "Hub",
        inputs: [Port("agent", "Agent", "agent", required: false), Port("brief", "Brief", "text", required: false), Port("context", "Context", "text", required: false, multiple: true)],
        outputs: [Port("hub", "Hub", "hub"), Port("answer", "Answer", "answer")],
        properties: []) with
    { IsHelper = true };

    /// <summary>Lead Agent (R7.10), which calls the Agents in its frame. Not in <see cref="All"/>.</summary>
    public static WidgetDescriptor Lead { get; } = Widget("flowchemy.lead-agent", "Lead Agent", "Think", "Groups",
        inputs: [Port("task", "Task", "text"), Port("fromHelpers", "From helpers", "text", required: false, multiple: true)],
        outputs: [Port("answer", "Answer", "text"), Port("toHelpers", "To helpers", "text")],
        properties: []) with
    { Frame = new FrameDescriptor("toHelpers", "fromHelpers") { CallsHelpers = true } };

    /// <summary>Data Map (C6) with its ontology field. Not in <see cref="All"/>.</summary>
    public static WidgetDescriptor DataMap { get; } = Widget("flowchemy.data-map", "Data Map", "Gather", "Hub",
        inputs: [Port("tables", "Tables", "table-source", required: false, multiple: true), Port("documents", "Documents", "knowledge", required: false, multiple: true)],
        outputs: [Port("ontology", "Ontology", "ontology")],
        properties: [Property("ontologyName", "Ontology", Editors.Ontology, required: true)]);

    /// <summary>Data Source (R2.3). Not in <see cref="All"/>.</summary>
    public static WidgetDescriptor DataSource { get; } = Widget("flowchemy.data-source", "Data Source", "Gather", "Storage",
        inputs: [],
        outputs: [Port("documents", "Documents", "documents"), Port("knowledge", "Knowledge", "knowledge")],
        properties: [Property("store", "Store", Editors.Store, required: true), Property("path", "Path", Editors.Path)]);

    /// <summary>Chat (R2.5). Not in <see cref="All"/>.</summary>
    public static WidgetDescriptor Chat { get; } = Widget("flowchemy.chat", "Chat", "Think", "Forum",
        inputs: [Port("knowledge", "Knowledge", "knowledge", multiple: true), Port("question", "Question", "text", required: false)],
        outputs: [Port("answer", "Answer", "answer")],
        properties: [Property("credential", "Connection", Editors.Credential, "credential"), Property("model", "Model", Editors.Text)]);

    /// <summary>For Each (R2.17): a frame widget. Not in <see cref="All"/>.</summary>
    public static WidgetDescriptor ForEach { get; } = Widget("flowchemy.for-each", "For Each", "Steer", "Repeat",
        inputs: [Port("list", "List", "text", required: false), Port("result", "Result", "text", required: false)],
        outputs: [Port("item", "Item", "text"), Port("results", "Results", "table")],
        properties: []) with
    { Frame = new FrameDescriptor("item", "result") };

    /// <summary>Variables (R9.9): rows, each an output too. Not in <see cref="All"/>.</summary>
    public static WidgetDescriptor Variables { get; } = Widget("flowchemy.start", "Variables", "Gather", "DataObject",
        inputs: [],
        outputs: [Port("values", "All values", "text")],
        properties: [Property("rows", "Variables", Editors.Variables, "variables")]) with
    { VariablesProperty = "rows", VariableOutputs = true };

    /// <summary>A package's widget that asks for run inputs (R2.18) in lines of its own, as Start did. Not in <see cref="All"/>.</summary>
    public static WidgetDescriptor Start { get; } = Widget("flowchemy.start", "Start", "Steer", "PlayArrow",
        inputs: [],
        outputs: [Port("values", "Inputs", "text")],
        properties: [Property("inputs", "Inputs", Editors.KeyValue, "dictionary")]) with
    { VariablesProperty = "inputs" };

    /// <summary>Data Table: a database credential and a query (not in <see cref="All"/>).</summary>
    public static WidgetDescriptor DataTable { get; } = Widget("flowchemy.data-table", "Data Table", "Gather", "TableChart",
        inputs: [], outputs: [Port("table", "Table", "table"), Port("source", "Source", "table-source")],
        properties:
        [
            Property("connection", "Database", Editors.Credential, "credential"),
            Property("query", "SELECT", Editors.Query, QueryText.ValueType),
            Property("ontology", "Ontology", Editors.Ontology),
        ]);

    /// <summary>A widget that reads a table, with its own names for every field (R6.6). Not in <see cref="All"/>.</summary>
    public static WidgetDescriptor TableReader { get; } = Widget("test.table-reader", "Table Reader", "Testing", null,
        inputs: [], outputs: [Port("what", "What", "table-source")],
        properties:
        [
            Property("database", "Database", Editors.Credential, "credential"),
            Property("object", "Object", Editors.Table),
            Property("select", "SELECT", Editors.Query, QueryText.ValueType),
            Property("store", "Store", Editors.Store),
            Property("file", "File", Editors.Path),
            Property("tab", "Tab", Editors.Sheet),
        ]);

    /// <summary>A widget that guesses and takes corrections (DEC-093): an overrides property, never shown on the card.</summary>
    public static WidgetDescriptor Extract { get; } = Widget("flowchemy.extract", "Extract", "Gather", "TableView",
        inputs: [], outputs: [Port("table", "Table", "table")],
        properties:
        [
            Property("name", "Table name", Editors.Text),
            Property("overrides", "Corrections", Editors.Overrides, Editors.Overrides, group: PropertyGroup.Advanced),
        ]);

    public static IReadOnlyList<WidgetDescriptor> All { get; } = [TextInput, DocumentLoader, PromptTemplate, LlmChat, TextOutput, DocumentSink, Fields];

    private static WidgetDescriptor Widget(
        string typeId, string name, string category, string? icon, IReadOnlyList<PortDescriptor> inputs, IReadOnlyList<PortDescriptor> outputs, IReadOnlyList<PropertyDescriptor> properties) => new()
        {
            TypeId = typeId,
            Name = name,
            Category = category,
            Icon = icon,
            Description = $"The {name} widget.",
            Version = 1,
            CategoryOrder = WidgetCategories.OrderOf(category),
            Audience = typeId == "flowchemy.document-loader" ? WidgetAudience.Expert : WidgetAudience.Everyone,
            Inputs = inputs,
            Outputs = outputs,
            Properties = properties,
        };

    private static PortDescriptor Port(string id, string label, string dataType, bool required = true, bool multiple = false, string? description = null) =>
        new(id, label, dataType, required, multiple, description);

    private static PropertyDescriptor Property(
        string id,
        string label,
        string editor,
        string valueType = "string",
        bool required = false,
        PropertyGroup group = PropertyGroup.Basic,
        JsonNode? defaultValue = null,
        double? min = null,
        double? max = null,
        string? description = null,
        IReadOnlyList<string>? options = null,
        bool sendsToServer = false) => new()
        {
            Id = id,
            Label = label,
            Editor = editor,
            ValueType = valueType,
            Required = required,
            Group = group,
            Default = defaultValue,
            Min = min,
            Max = max,
            Description = description,
            Options = options,
            SendsToServer = sendsToServer,
        };
}
