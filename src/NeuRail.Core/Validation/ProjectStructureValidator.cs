using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Core.Variables;

namespace NeuRail.Core.Validation;

/// <summary>
/// Checks the structure of a parsed project file (<c>docs/WORKFLOW_FORMAT.md</c> §3) before it is deserialized:
/// format and version, required fields, JSON types, id rules, duplicate ids, link syntax and named inputs, and the
/// counts in <see cref="ProjectReadOptions"/>.
/// </summary>
internal static class ProjectStructureValidator
{
    private const int MaxNameLength = 100;

    // The largest width or height a frame may have, in canvas units.
    private const double MaxCanvasExtent = 100_000;

    private static readonly string[] ProjectFields =
        ["$schema", "format", "formatVersion", "name", "description", "category", "configuration", "exportedAt", "exportedBy", "workflows"];

    private static readonly string[] ConfigurationFields = ["defaultAssistant", "widgetTimeoutSeconds", "credentials", "assistants", "stores", "variables", "agents"];

    private static readonly string[] AgentFields =
        ["name", "purpose", "assistant", "model", "role", "roleDials", "instructions", "temperature", "tools", "maxOutputTokens", "maxSteps", "maxTokens", "askBeforeEveryCall"];

    private static readonly string[] VariableFields = ["name", "type", "value"];

    private static readonly string[] WorkflowFields = ["id", "name", "widgets", "links", "frames", "viewport"];
    private static readonly string[] FrameFields = ["id", "owner", "position", "size", "widgets"];
    private static readonly string[] SizeFields = ["width", "height"];
    private static readonly string[] WidgetFields = ["id", "type", "version", "label", "position", "properties", "inputs", "result", "breakpoints", "collapsed"];
    private static readonly string[] ResultFields = ["show", "name", "outputs"];
    private static readonly string[] LinkEnds = ["from", "to"];
    private static readonly string[] LinkFields = ["from", "to", "name"];
    private static readonly string[] InputFields = ["names", "combine", "ifSourceFails"];
    private static readonly string[] CombineValues = ["list", "concatenate", "mergeByName", "zip"];
    private static readonly string[] SourceFailureValues = ["wait", "continue", "stop"];
    private static readonly string[] PositionFields = ["x", "y"];
    private static readonly string[] ViewportFields = ["x", "y", "zoom"];

    /// <summary>Adds every structural issue in <paramref name="root"/> to <paramref name="issues"/>.</summary>
    /// <param name="root">The parsed file.</param>
    /// <param name="issues">Receives the issues found.</param>
    /// <param name="options">The limits on counts.</param>
    public static void Validate(JsonNode? root, List<ValidationIssue> issues, ProjectReadOptions options)
    {
        if (root is not JsonObject project || !IsNeuRailProject(project))
        {
            issues.Add(Error(
                IssueCodes.NotANeuRailFile,
                "format",
                $"This isn't a NeuRail project: \"format\" is missing or isn't \"{ProjectDocument.FormatName}\".",
                $"Export the project from NeuRail, or add \"format\": \"{ProjectDocument.FormatName}\"."));
            return;
        }

        var version = RequireInteger(project, "formatVersion", string.Empty, issues);
        if (version > ProjectDocument.CurrentFormatVersion)
        {
            issues.Add(Error(
                IssueCodes.UnsupportedFormatVersion,
                "formatVersion",
                $"This file uses format version {version}; this version of NeuRail reads up to version {ProjectDocument.CurrentFormatVersion}.",
                "Update NeuRail, then import the file again."));
            return;
        }

        ReportUnknownFields(project, ProjectFields, string.Empty, issues);
        RequireString(project, "name", string.Empty, issues, MaxNameLength);
        OptionalString(project, "$schema", string.Empty, issues);
        OptionalString(project, "description", string.Empty, issues);
        OptionalString(project, "category", string.Empty, issues, ProjectDocument.MaxCategoryLength);
        ValidateConfiguration(project, issues);
        OptionalString(project, "exportedAt", string.Empty, issues);
        OptionalString(project, "exportedBy", string.Empty, issues);

        var workflows = RequireArray(project, "workflows", string.Empty, issues);
        if (workflows is null)
        {
            return;
        }

        if (workflows.Count == 0)
        {
            issues.Add(Error(
                IssueCodes.RequiredFieldMissing,
                "workflows",
                "The project has no workflows.",
                "Add one, e.g. { \"id\": \"main\", \"name\": \"Main\", \"widgets\": [], \"links\": [] }."));
            return;
        }

        if (workflows.Count > options.MaxWorkflows)
        {
            issues.Add(TooMany("workflows", workflows.Count, options.MaxWorkflows, "workflows", "Split the project into several projects."));
            return;
        }

        var workflowIds = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < workflows.Count; i++)
        {
            ValidateWorkflow(workflows[i], $"workflows[{i}]", workflowIds, issues, options);
        }
    }

    /// <summary>
    /// Adds every structural issue in a single workflow (<see cref="Serialization.WorkflowSerializer"/>) to
    /// <paramref name="issues"/>; paths start at the workflow.
    /// </summary>
    /// <param name="root">The parsed workflow.</param>
    /// <param name="issues">Receives the issues found.</param>
    /// <param name="options">The limits on counts.</param>
    public static void ValidateWorkflowDocument(JsonNode? root, List<ValidationIssue> issues, ProjectReadOptions options) =>
        ValidateWorkflow(root, string.Empty, new HashSet<string>(StringComparer.Ordinal), issues, options);

    private static void ValidateConfiguration(JsonObject project, List<ValidationIssue> issues)
    {
        if (OptionalObject(project, "configuration", string.Empty, issues) is not { } configuration)
        {
            return;
        }

        const string path = "configuration";
        ReportUnknownFields(configuration, ConfigurationFields, path, issues);
        OptionalString(configuration, "defaultAssistant", path, issues, ProjectConfiguration.MaxNameLength);
        if (configuration["widgetTimeoutSeconds"] is { } timeout)
        {
            var fieldPath = Join(path, "widgetTimeoutSeconds");
            if (timeout.GetValueKind() != JsonValueKind.Number || !timeout.AsValue().TryGetValue<int>(out var seconds))
            {
                issues.Add(WrongType(fieldPath, "a whole number"));
            }
            else if (seconds is < 1 or > ProjectConfiguration.MaxWidgetTimeoutSeconds)
            {
                issues.Add(Error(
                    IssueCodes.InvalidFieldValue,
                    fieldPath,
                    $"\"widgetTimeoutSeconds\" must be from 1 to {ProjectConfiguration.MaxWidgetTimeoutSeconds}.",
                    "Choose a time in that range, or leave it out to use the server's limit."));
            }
        }

        ValidateVariables(configuration, path, issues);
        ValidateAgents(configuration, path, issues);
        foreach (var list in new[] { "credentials", "assistants", "stores" })
        {
            if (configuration[list] is not { } node)
            {
                continue;
            }

            var listPath = Join(path, list);
            if (node is not JsonArray names
                || names.Count > ProjectConfiguration.MaxNames
                || names.Any(name => name?.GetValueKind() != JsonValueKind.String || name.GetValue<string>().Length is 0 or > ProjectConfiguration.MaxNameLength))
            {
                issues.Add(Error(
                    IssueCodes.InvalidFieldValue,
                    listPath,
                    $"\"{list}\" must be a list of at most {ProjectConfiguration.MaxNames} names of 1 to {ProjectConfiguration.MaxNameLength} characters.",
                    "List the names the project may use, or leave the field out to allow all of them."));
            }
        }
    }

    // The project's variables (R9.8): exported in clear, so a value that looks like a secret stops the import.
    private static void ValidateVariables(JsonObject configuration, string path, List<ValidationIssue> issues)
    {
        if (configuration["variables"] is not { } node)
        {
            return;
        }

        var listPath = Join(path, "variables");
        if (node is not JsonArray rows)
        {
            issues.Add(WrongType(listPath, "a list"));
            return;
        }

        if (rows.Count > ProjectVariable.MaxPerProject)
        {
            issues.Add(TooMany(listPath, rows.Count, ProjectVariable.MaxPerProject, "variables", "Remove some of them."));
            return;
        }

        var read = new List<ProjectVariable>();
        for (var i = 0; i < rows.Count; i++)
        {
            var rowPath = $"{listPath}[{i}]";
            if (rows[i] is not JsonObject row)
            {
                issues.Add(WrongType(rowPath, "an object"));
                continue;
            }

            ReportUnknownFields(row, VariableFields, rowPath, issues);
            var type = row.TryGetPropertyValue("type", out var typeNode) ? VariableTypes.FromJsonName(typeNode is JsonValue text && text.GetValueKind() == JsonValueKind.String ? text.GetValue<string>() : null) : VariableType.Text;
            if (type is null)
            {
                issues.Add(WrongType(Join(rowPath, "type"), "text, longText, number or yesNo"));
                continue;
            }

            if (!IsText(row["name"], out var name) || !IsText(row["value"], out var value))
            {
                issues.Add(WrongType(Join(rowPath, IsText(row["name"], out _) ? "value" : "name"), "a string"));
                continue;
            }

            var variable = new ProjectVariable(name, value) { Type = type.Value };
            if (variable.Problem() is { } problem)
            {
                issues.Add(Error(variable.HoldsSecret() ? IssueCodes.SecretInProperty : IssueCodes.InvalidFieldValue, rowPath, problem, "Correct the variable in the file, then import it again."));
            }

            read.Add(variable);
        }

        if (ProjectVariable.ProblemOf(read) is { } together)
        {
            issues.Add(Error(IssueCodes.InvalidFieldValue, listPath, together, "Give each variable its own name, and shorten or remove some."));
        }
    }

    // The project's agents (R10.6): each names an assistant and holds no secret, so the file can carry them.
    private static void ValidateAgents(JsonObject configuration, string path, List<ValidationIssue> issues)
    {
        if (configuration["agents"] is not { } node)
        {
            return;
        }

        var listPath = Join(path, "agents");
        if (node is not JsonArray rows)
        {
            issues.Add(WrongType(listPath, "a list"));
            return;
        }

        if (rows.Count > AgentDefinition.MaxPerProject)
        {
            issues.Add(TooMany(listPath, rows.Count, AgentDefinition.MaxPerProject, "agents", "Remove some of them."));
            return;
        }

        var read = new List<AgentDefinition>();
        for (var i = 0; i < rows.Count; i++)
        {
            var rowPath = $"{listPath}[{i}]";
            if (rows[i] is not JsonObject row)
            {
                issues.Add(WrongType(rowPath, "an object"));
                continue;
            }

            ReportUnknownFields(row, AgentFields, rowPath, issues);
            AgentDefinition? agent;
            try
            {
                agent = row.Deserialize(NeuRailJsonContext.Default.AgentDefinition);
            }
            catch (JsonException)
            {
                agent = null;
            }

            if (agent is null)
            {
                issues.Add(WrongType(rowPath, "an agent: a name, and settings of the kinds docs/WORKFLOW_FORMAT.md lists"));
                continue;
            }

            if (agent.Problem() is { } problem)
            {
                issues.Add(Error(IssueCodes.InvalidFieldValue, rowPath, problem, "Correct the agent in the file, then import it again."));
                continue;
            }

            read.Add(agent);
        }

        if (AgentDefinition.ProblemOf(read) is { } together)
        {
            issues.Add(Error(IssueCodes.InvalidFieldValue, listPath, together, "Give each agent its own name."));
        }
    }

    private static bool IsText(JsonNode? node, out string text)
    {
        text = node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : string.Empty;
        return node is JsonValue && node.GetValueKind() == JsonValueKind.String;
    }

    private static bool IsNeuRailProject(JsonObject project) =>
        project["format"] is JsonValue format
        && format.GetValueKind() == JsonValueKind.String
        && format.GetValue<string>() == ProjectDocument.FormatName;

    private static void ValidateWorkflow(
        JsonNode? node, string path, HashSet<string> workflowIds, List<ValidationIssue> issues, ProjectReadOptions options)
    {
        if (node is not JsonObject workflow)
        {
            issues.Add(WrongType(path.Length == 0 ? "the workflow" : path, "an object"));
            return;
        }

        ReportUnknownFields(workflow, WorkflowFields, path, issues);
        RequireId(workflow, path, workflowIds, issues);
        RequireString(workflow, "name", path, issues);

        var widgetIds = new HashSet<string>(StringComparer.Ordinal);
        var inputNames = new Dictionary<PortAddress, HashSet<string>>();
        var widgets = RequireArray(workflow, "widgets", path, issues);
        var links = RequireArray(workflow, "links", path, issues);
        if (widgets?.Count > options.MaxWidgetsPerWorkflow || links?.Count > options.MaxLinksPerWorkflow)
        {
            // Each widget and link is checked only when the counts are within limits, so an oversized file costs little.
            if (widgets?.Count > options.MaxWidgetsPerWorkflow)
            {
                issues.Add(TooMany(Join(path, "widgets"), widgets.Count, options.MaxWidgetsPerWorkflow, "widgets", "Split the workflow into several workflows."));
            }

            if (links?.Count > options.MaxLinksPerWorkflow)
            {
                issues.Add(TooMany(Join(path, "links"), links.Count, options.MaxLinksPerWorkflow, "links", "Split the workflow into several workflows."));
            }

            return;
        }

        for (var i = 0; widgets is not null && i < widgets.Count; i++)
        {
            ValidateWidget(widgets[i], Join(path, $"widgets[{i}]"), widgetIds, inputNames, issues);
        }

        for (var i = 0; links is not null && i < links.Count; i++)
        {
            ValidateLink(links[i], Join(path, $"links[{i}]"), widgetIds, inputNames, issues);
        }

        ValidateFrames(workflow, path, widgetIds, issues, options);

        var viewport = OptionalObject(workflow, "viewport", path, issues);
        if (viewport is not null)
        {
            var viewportPath = Join(path, "viewport");
            ReportUnknownFields(viewport, ViewportFields, viewportPath, issues);
            RequireNumber(viewport, "x", viewportPath, issues);
            RequireNumber(viewport, "y", viewportPath, issues);
            RequireNumber(viewport, "zoom", viewportPath, issues);
        }
    }

    // Frames (DEC-074): optional; each names its owner and member widgets by id. A widget sits in at most one frame,
    // an owner is never inside a frame (frames don't nest) and owns one frame at most.
    private static void ValidateFrames(JsonObject workflow, string path, HashSet<string> widgetIds, List<ValidationIssue> issues, ProjectReadOptions options)
    {
        if (workflow["frames"] is not { } node)
        {
            return;
        }

        var framesPath = Join(path, "frames");
        if (node is not JsonArray frames)
        {
            issues.Add(WrongType(framesPath, "an array"));
            return;
        }

        if (frames.Count > options.MaxFramesPerWorkflow)
        {
            issues.Add(TooMany(framesPath, frames.Count, options.MaxFramesPerWorkflow, "frames", "Remove some For Each frames, or split the workflow."));
            return;
        }

        var frameIds = new HashSet<string>(StringComparer.Ordinal);
        var memberOf = new Dictionary<string, string>(StringComparer.Ordinal);
        var owners = new Dictionary<string, string>(StringComparer.Ordinal);
        var parsed = new List<(string Path, string? Owner)>();
        for (var i = 0; i < frames.Count; i++)
        {
            var framePath = $"{framesPath}[{i}]";
            if (frames[i] is not JsonObject frame)
            {
                issues.Add(WrongType(framePath, "an object"));
                continue;
            }

            ReportUnknownFields(frame, FrameFields, framePath, issues);
            RequireId(frame, framePath, frameIds, issues);
            var frameId = frame["id"] is JsonValue idValue && idValue.GetValueKind() == JsonValueKind.String ? idValue.GetValue<string>() : $"#{i}";
            var owner = RequireString(frame, "owner", framePath, issues);
            if (owner is not null && !widgetIds.Contains(owner))
            {
                issues.Add(Error(IssueCodes.FrameWidgetUnknown, Join(framePath, "owner"), $"The frame \"{frameId}\" belongs to widget \"{owner}\", which isn't in this workflow.", "Check the widget ids in this workflow, or remove the frame."));
                owner = null;
            }
            else if (owner is not null && !owners.TryAdd(owner, frameId))
            {
                issues.Add(Error(IssueCodes.FrameOverlap, Join(framePath, "owner"), $"Widget \"{owner}\" owns two frames, \"{owners[owner]}\" and \"{frameId}\".", "Remove one of the frames."));
            }

            var position = RequireObject(frame, "position", framePath, issues);
            if (position is not null)
            {
                var positionPath = Join(framePath, "position");
                ReportUnknownFields(position, PositionFields, positionPath, issues);
                RequireNumber(position, "x", positionPath, issues);
                RequireNumber(position, "y", positionPath, issues);
            }

            var size = RequireObject(frame, "size", framePath, issues);
            if (size is not null)
            {
                var sizePath = Join(framePath, "size");
                ReportUnknownFields(size, SizeFields, sizePath, issues);
                RequirePositive(size, "width", sizePath, issues);
                RequirePositive(size, "height", sizePath, issues);
            }

            var members = RequireArray(frame, "widgets", framePath, issues);
            if (members is not null && members.Count > options.MaxWidgetsPerWorkflow)
            {
                // A frame can't hold more widgets than its workflow, so a huge list stops here, before an issue per entry.
                issues.Add(TooMany(Join(framePath, "widgets"), members.Count, options.MaxWidgetsPerWorkflow, "widgets", "List each widget of the workflow at most once."));
                continue;
            }

            for (var j = 0; members is not null && j < members.Count; j++)
            {
                var memberPath = $"{Join(framePath, "widgets")}[{j}]";
                if (members[j] is not JsonValue value || value.GetValueKind() != JsonValueKind.String)
                {
                    issues.Add(WrongType(memberPath, "a string"));
                    continue;
                }

                var member = value.GetValue<string>();
                if (!widgetIds.Contains(member))
                {
                    issues.Add(Error(IssueCodes.FrameWidgetUnknown, memberPath, $"The frame \"{frameId}\" holds widget \"{member}\", which isn't in this workflow.", "Check the widget ids in this workflow."));
                }
                else if (member == owner)
                {
                    issues.Add(Error(IssueCodes.FrameOverlap, memberPath, $"Widget \"{member}\" owns the frame \"{frameId}\", so it can't also be inside it.", "Move the widget out of its own frame."));
                }
                else if (!memberOf.TryAdd(member, frameId))
                {
                    issues.Add(Error(IssueCodes.FrameOverlap, memberPath, $"Widget \"{member}\" is in two frames, \"{memberOf[member]}\" and \"{frameId}\".", "Keep it in one frame."));
                }
            }

            parsed.Add((framePath, owner));
        }

        foreach (var (framePath, owner) in parsed)
        {
            if (owner is not null && memberOf.TryGetValue(owner, out var outer))
            {
                issues.Add(Error(IssueCodes.FrameOverlap, Join(framePath, "owner"), $"Widget \"{owner}\" owns a frame but sits inside the frame \"{outer}\"; frames don't nest.", "Move the widget out of the outer frame, or remove one of the frames."));
            }
        }
    }

    private static void RequirePositive(JsonObject parent, string name, string parentPath, List<ValidationIssue> issues)
    {
        var path = Join(parentPath, name);
        if (TryGetRequired(parent, name, path, issues, out var node)
            && (node.GetValueKind() != JsonValueKind.Number || !node.AsValue().TryGetValue<double>(out var value) || value <= 0 || value > MaxCanvasExtent))
        {
            issues.Add(WrongType(path, $"a number above 0 and at most {MaxCanvasExtent}"));
        }
    }

    private static void ValidateWidget(
        JsonNode? node, string path, HashSet<string> widgetIds, Dictionary<PortAddress, HashSet<string>> inputNames, List<ValidationIssue> issues)
    {
        if (node is not JsonObject widget)
        {
            issues.Add(WrongType(path, "an object"));
            return;
        }

        ReportUnknownFields(widget, WidgetFields, path, issues);
        RequireId(widget, path, widgetIds, issues);
        RequireString(widget, "type", path, issues);
        RequireInteger(widget, "version", path, issues);
        OptionalString(widget, "label", path, issues);
        OptionalObject(widget, "properties", path, issues);

        var position = RequireObject(widget, "position", path, issues);
        if (position is not null)
        {
            var positionPath = Join(path, "position");
            ReportUnknownFields(position, PositionFields, positionPath, issues);
            RequireNumber(position, "x", positionPath, issues);
            RequireNumber(position, "y", positionPath, issues);
        }

        ValidateResult(widget, path, issues);
        if (widget.TryGetPropertyValue("collapsed", out var collapsed) && collapsed?.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False))
        {
            issues.Add(WrongType(Join(path, "collapsed"), "true or false"));
        }

        Breakpoints(widget, path, issues);
        var inputs = OptionalObject(widget, "inputs", path, issues);
        if (inputs is not null && widget["id"] is JsonValue id && id.GetValueKind() == JsonValueKind.String)
        {
            foreach (var (port, settings) in inputs)
            {
                ValidateInput(id.GetValue<string>(), port, settings, Join(path, $"inputs.{port}"), inputNames, issues);
            }
        }
    }

    // Show as result (R9.4): on or off, a name, and names by output.
    private static void ValidateResult(JsonObject widget, string path, List<ValidationIssue> issues)
    {
        if (OptionalObject(widget, "result", path, issues) is not { } result)
        {
            return;
        }

        var at = Join(path, "result");
        ReportUnknownFields(result, ResultFields, at, issues);
        if (result["show"] is { } show && show.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False))
        {
            issues.Add(WrongType(Join(at, "show"), "true or false"));
        }

        OptionalString(result, "name", at, issues);
        ResultName(result["name"], Join(at, "name"), issues);
        if (OptionalObject(result, "outputs", at, issues) is not { } outputs)
        {
            return;
        }

        if (outputs.Count > ResultSettings.MaxOutputs)
        {
            issues.Add(TooMany(Join(at, "outputs"), outputs.Count, ResultSettings.MaxOutputs, "outputs", "Name each output of the widget at most once."));
            return;
        }

        foreach (var (port, name) in outputs)
        {
            var portPath = Join(at, $"outputs.{port}");
            if (name is not JsonValue value || value.GetValueKind() != JsonValueKind.String)
            {
                issues.Add(WrongType(portPath, "a string"));
            }

            ResultName(name, portPath, issues);
        }
    }

    private static void ResultName(JsonNode? name, string path, List<ValidationIssue> issues)
    {
        if (name is JsonValue value && value.GetValueKind() == JsonValueKind.String && value.GetValue<string>().Length > ResultSettings.MaxNameLength)
        {
            issues.Add(Error(IssueCodes.InvalidFieldValue, path, $"A result's name has at most {ResultSettings.MaxNameLength} characters.", "Shorten it."));
        }
    }

    // Breakpoints (DEC-070): at most 20 distinct names such as "before" or "before-query".
    private static void Breakpoints(JsonObject widget, string path, List<ValidationIssue> issues)
    {
        if (widget["breakpoints"] is not { } node)
        {
            return;
        }

        var at = Join(path, "breakpoints");
        if (node is not JsonArray names)
        {
            issues.Add(WrongType(at, "an array"));
            return;
        }

        if (names.Count > 20
            || names.Any(name => name is not JsonValue value || value.GetValueKind() != JsonValueKind.String || !IsBreakpointName(value.GetValue<string>()))
            || names.Select(name => name!.GetValue<string>()).Distinct(StringComparer.Ordinal).Count() != names.Count)
        {
            issues.Add(Error(
                IssueCodes.InvalidFieldValue,
                at,
                "\"breakpoints\" holds at most 20 different names of lower-case letters, digits and dashes, such as \"before\".",
                "Remove the breakpoints, or fix their names."));
        }
    }

    private static bool IsBreakpointName(string name) =>
        name.Length is >= 1 and <= 40 && char.IsAsciiLetterLower(name[0]) && name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-');

    private static void ValidateInput(
        string widgetId, string port, JsonNode? node, string path, Dictionary<PortAddress, HashSet<string>> inputNames, List<ValidationIssue> issues)
    {
        if (!Identifiers.IsValidPortId(port))
        {
            issues.Add(Error(IssueCodes.InvalidFieldValue, path, $"\"{port}\" isn't a valid input port id.", "Use the port id from the widget, for example \"input\"."));
            return;
        }

        if (node is null || AsObject(node, path, issues) is not { } settings)
        {
            if (node is null)
            {
                issues.Add(WrongType(path, "an object"));
            }

            return;
        }

        ReportUnknownFields(settings, InputFields, path, issues);
        OptionalChoice(settings, "combine", CombineValues, path, issues);
        OptionalChoice(settings, "ifSourceFails", SourceFailureValues, path, issues);
        if (settings["names"] is not { } namesNode)
        {
            return;
        }

        var namesPath = Join(path, "names");
        if (namesNode is not JsonArray names)
        {
            issues.Add(WrongType(namesPath, "an array"));
            return;
        }

        var declared = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < names.Count; i++)
        {
            var namePath = $"{namesPath}[{i}]";
            if (names[i] is not JsonValue value || value.GetValueKind() != JsonValueKind.String)
            {
                issues.Add(WrongType(namePath, "a string"));
            }
            else if (!Identifiers.IsValidPortId(value.GetValue<string>()))
            {
                issues.Add(Error(
                    IssueCodes.InvalidFieldValue,
                    namePath,
                    $"\"{value.GetValue<string>()}\" isn't a valid input name.",
                    "Start with a lowercase letter, then use letters and digits only, for example \"tone\"."));
            }
            else if (!declared.Add(value.GetValue<string>()))
            {
                issues.Add(Error(IssueCodes.DuplicateId, namePath, $"The input name \"{value.GetValue<string>()}\" is used more than once.", "Rename one of them."));
            }
        }

        inputNames[new PortAddress(widgetId, port)] = declared;
    }

    private static void OptionalChoice(JsonObject parent, string name, string[] choices, string parentPath, List<ValidationIssue> issues)
    {
        if (parent[name] is { } node
            && (node.GetValueKind() != JsonValueKind.String || Array.IndexOf(choices, node.GetValue<string>()) < 0))
        {
            issues.Add(WrongType(Join(parentPath, name), $"one of {string.Join(", ", choices.Select(choice => $"\"{choice}\""))}"));
        }
    }

    private static void ValidateLink(
        JsonNode? node, string path, HashSet<string> widgetIds, Dictionary<PortAddress, HashSet<string>> inputNames, List<ValidationIssue> issues)
    {
        if (node is not JsonObject link)
        {
            issues.Add(WrongType(path, "an object"));
            return;
        }

        ReportUnknownFields(link, LinkFields, path, issues);
        PortAddress? target = null;
        foreach (var end in LinkEnds)
        {
            var text = RequireString(link, end, path, issues);
            if (text is null)
            {
                continue;
            }

            var endPath = Join(path, end);
            if (!PortAddress.TryParse(text, out var address))
            {
                issues.Add(Error(
                    IssueCodes.InvalidLink,
                    endPath,
                    $"\"{text}\" isn't in widgetId.portId form.",
                    "Write it like \"llm.prompt\": the widget id, a dot, then the port id."));
            }
            else if (!widgetIds.Contains(address.WidgetId))
            {
                issues.Add(Error(
                    IssueCodes.LinkToUnknownWidget,
                    endPath,
                    $"\"{text}\" refers to widget \"{address.WidgetId}\", which isn't in this workflow.",
                    "Check the widget ids in this workflow."));
            }
            else if (end == "to")
            {
                target = address;
            }
        }

        if (link["name"] is not { } nameNode)
        {
            return;
        }

        var namePath = Join(path, "name");
        if (nameNode.GetValueKind() != JsonValueKind.String)
        {
            issues.Add(WrongType(namePath, "a string"));
        }
        else if (target is { } input && !(inputNames.TryGetValue(input, out var names) && names.Contains(nameNode.GetValue<string>())))
        {
            issues.Add(Error(
                IssueCodes.InvalidLink,
                namePath,
                $"\"{input}\" has no named input \"{nameNode.GetValue<string>()}\".",
                $"Add it to the widget's \"inputs.{input.PortId}.names\", or remove the link's name."));
        }
    }

    private static void RequireId(JsonObject parent, string parentPath, HashSet<string> seen, List<ValidationIssue> issues)
    {
        var id = RequireString(parent, "id", parentPath, issues);
        if (id is null)
        {
            return;
        }

        var path = Join(parentPath, "id");
        if (!Identifiers.IsValidId(id))
        {
            issues.Add(Error(
                IssueCodes.InvalidId,
                path,
                $"\"{id}\" isn't a valid id.",
                "Use 1 to 64 lowercase letters, digits and '-', for example \"llm-2\"."));
        }
        else if (!seen.Add(id))
        {
            issues.Add(Error(IssueCodes.DuplicateId, path, $"The id \"{id}\" is used more than once.", "Rename one of them."));
        }
    }

    private static string? RequireString(
        JsonObject parent, string name, string parentPath, List<ValidationIssue> issues, int maxLength = int.MaxValue)
    {
        var path = Join(parentPath, name);
        if (!TryGetRequired(parent, name, path, issues, out var node))
        {
            return null;
        }

        if (node.GetValueKind() != JsonValueKind.String)
        {
            issues.Add(WrongType(path, "a string"));
            return null;
        }

        var text = node.GetValue<string>();
        if (text.Length == 0)
        {
            issues.Add(Missing(path, name));
            return null;
        }

        if (text.Length > maxLength)
        {
            issues.Add(Error(IssueCodes.InvalidFieldValue, path, $"\"{name}\" is longer than {maxLength} characters.", "Shorten it."));
            return null;
        }

        return text;
    }

    private static int? RequireInteger(JsonObject parent, string name, string parentPath, List<ValidationIssue> issues)
    {
        var path = Join(parentPath, name);
        if (!TryGetRequired(parent, name, path, issues, out var node))
        {
            return null;
        }

        if (node.GetValueKind() != JsonValueKind.Number || !node.AsValue().TryGetValue<int>(out var value) || value < 1)
        {
            issues.Add(WrongType(path, "a whole number of at least 1"));
            return null;
        }

        return value;
    }

    private static void RequireNumber(JsonObject parent, string name, string parentPath, List<ValidationIssue> issues)
    {
        var path = Join(parentPath, name);
        if (TryGetRequired(parent, name, path, issues, out var node)
            && (node.GetValueKind() != JsonValueKind.Number || !node.AsValue().TryGetValue<double>(out _)))
        {
            issues.Add(WrongType(path, "a number"));
        }
    }

    private static JsonArray? RequireArray(JsonObject parent, string name, string parentPath, List<ValidationIssue> issues)
    {
        var path = Join(parentPath, name);
        if (!TryGetRequired(parent, name, path, issues, out var node))
        {
            return null;
        }

        if (node is JsonArray array)
        {
            return array;
        }

        issues.Add(WrongType(path, "an array"));
        return null;
    }

    private static JsonObject? RequireObject(JsonObject parent, string name, string parentPath, List<ValidationIssue> issues)
    {
        var path = Join(parentPath, name);
        return TryGetRequired(parent, name, path, issues, out var node) ? AsObject(node, path, issues) : null;
    }

    private static JsonObject? OptionalObject(JsonObject parent, string name, string parentPath, List<ValidationIssue> issues) =>
        parent[name] is { } node ? AsObject(node, Join(parentPath, name), issues) : null;

    private static void OptionalString(
        JsonObject parent, string name, string parentPath, List<ValidationIssue> issues, int maxLength = int.MaxValue)
    {
        if (parent[name] is not { } node)
        {
            return;
        }

        if (node.GetValueKind() != JsonValueKind.String)
        {
            issues.Add(WrongType(Join(parentPath, name), "a string"));
        }
        else if (node.GetValue<string>().Length > maxLength)
        {
            issues.Add(Error(IssueCodes.InvalidFieldValue, Join(parentPath, name), $"\"{name}\" is longer than {maxLength} characters.", "Shorten it."));
        }
    }

    private static JsonObject? AsObject(JsonNode node, string path, List<ValidationIssue> issues)
    {
        if (node is JsonObject value)
        {
            return value;
        }

        issues.Add(WrongType(path, "an object"));
        return null;
    }

    private static bool TryGetRequired(
        JsonObject parent, string name, string path, List<ValidationIssue> issues, [NotNullWhen(true)] out JsonNode? node)
    {
        node = parent[name];
        if (node is not null)
        {
            return true;
        }

        issues.Add(Missing(path, name));
        return false;
    }

    private static void ReportUnknownFields(JsonObject value, string[] knownFields, string path, List<ValidationIssue> issues)
    {
        foreach (var (name, _) in value)
        {
            if (Array.IndexOf(knownFields, name) < 0)
            {
                var issue = ValidationIssue.Warning(
                    IssueCodes.UnknownField,
                    $"The field \"{name}\" isn't part of the format and is ignored.",
                    "Remove it, or check its spelling.");
                issues.Add(issue.AtPath(Join(path, name)));
            }
        }
    }

    private static ValidationIssue Missing(string path, string name) =>
        Error(IssueCodes.RequiredFieldMissing, path, $"The required field \"{name}\" is missing or empty.", $"Add it, e.g. \"{name}\": …");

    private static ValidationIssue WrongType(string path, string expected) =>
        Error(IssueCodes.InvalidFieldValue, path, $"\"{path}\" must be {expected}.", "Fix the value, or export the project from NeuRail again.");

    private static ValidationIssue TooMany(string path, int count, int max, string what, string recommendation) =>
        Error(IssueCodes.TooLargeOrTooDeep, path, $"There are {count} {what} here; NeuRail reads at most {max}.", recommendation);

    private static ValidationIssue Error(string code, string path, string message, string recommendation) =>
        ValidationIssue.Error(code, message, recommendation).AtPath(path);

    private static string Join(string parentPath, string name) => parentPath.Length == 0 ? name : $"{parentPath}.{name}";
}
