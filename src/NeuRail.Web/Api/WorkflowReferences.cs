using System.Text.Json.Nodes;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.References;
using NeuRail.Core.Validation;
using NeuRail.Core.Variables;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>
/// The workspace resources a workflow names in its properties: credentials, assistants, variables, API keys, tools and
/// document stores by name, and uploaded files by id. Step 6 of the import pipeline (<c>docs/WORKFLOW_FORMAT.md</c> §4):
/// a missing one is FCH5001 to FCH5005, FCH5012 or FCH5013, a warning on import and an error on a run. A resource the project's
/// Configuration doesn't allow is FCH5007.
/// </summary>
internal static class WorkflowReferences
{
    /// <summary>Finds the credentials and files a workflow names that the current workspace doesn't have.</summary>
    /// <param name="workflow">The workflow.</param>
    /// <param name="catalog">The widget catalog, to know which properties are credentials and files.</param>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="databases">The database credential kind, which knows which store a database's file is in.</param>
    /// <param name="severity">Warning on import, error on a run.</param>
    /// <param name="pathPrefix">Put before each path, such as <c>workflows[0].</c> on import.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <param name="configuration">The project's Configuration, whose lists limit what the workflow may use.</param>
    /// <returns>One issue per missing or refused reference.</returns>
    public static async Task<List<ValidationIssue>> CheckAsync(
        WorkflowDocument workflow,
        IWidgetCatalog catalog,
        NeuRailDbContext db,
        DatabaseCredentialKind databases,
        IssueSeverity severity,
        string pathPrefix,
        CancellationToken cancellationToken,
        ProjectConfiguration? configuration = null)
    {
        var credentials = Find(workflow, catalog, Editors.Credential)
            .Select(found => (found.Path, Name: Text(found.Value)))
            .Where(found => !string.IsNullOrWhiteSpace(found.Name))
            .ToList();
        var files = Find(workflow, catalog, Editors.File)
            .Select(found => (found.Path, Id: Text((found.Value as JsonObject)?["id"]), Name: Text((found.Value as JsonObject)?["name"])))
            .Where(found => !string.IsNullOrEmpty(found.Id))
            .ToList();

        // A connection names an assistant (a model) or a database (DEC-171).
        var issues = new List<ValidationIssue>();
        var models = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var data = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (credentials.Count > 0)
        {
            var names = credentials.Select(found => found.Name!).Distinct().ToList();
            data.UnionWith(await db.Credentials.AsNoTracking().Where(row => names.Contains(row.Name)).Select(row => row.Name).ToListAsync(cancellationToken));
            models.UnionWith(await db.Assistants.AsNoTracking().Where(row => names.Contains(row.Name)).Select(row => row.Name).ToListAsync(cancellationToken));
            issues.AddRange(credentials.Where(found => !data.Contains(found.Name!) && !models.Contains(found.Name!)).Select(found => new ValidationIssue(
                    IssueCodes.CredentialNotFound,
                    severity,
                    $"This workspace has no assistant or database connection named \"{found.Name}\".",
                    "Add it under Assistants or Credentials, or pick another one in the widget.")
                .AtPath(pathPrefix + found.Path)));
        }

        if (files.Count > 0)
        {
            var ids = files.Select(found => Guid.TryParse(found.Id, out var id) ? id : Guid.Empty).Distinct().ToList();
            var known = await db.Files.AsNoTracking().Where(row => ids.Contains(row.Id)).Select(row => row.Id).ToListAsync(cancellationToken);
            issues.AddRange(files.Where(found => !Guid.TryParse(found.Id, out var id) || !known.Contains(id)).Select(found => new ValidationIssue(
                    IssueCodes.FileNotFound,
                    severity,
                    $"This workspace has no file \"{found.Name ?? found.Id}\".",
                    "Upload the file, then pick it in the Data Source.")
                .AtPath(pathPrefix + found.Path)));
        }

        var assistants = Find(workflow, catalog, Editors.Assistant)
            .Select(found => (found.Path, Name: Text(found.Value)))
            .Where(found => !string.IsNullOrWhiteSpace(found.Name))
            .ToList();

        // An agent a widget names must be the project's, and its assistant is checked and held to the lists as one the
        // widget named itself (DEC-172).
        var throughAgents = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (path, name) in NamedAgents(workflow, catalog))
        {
            if (AgentDefinition.Find(configuration?.Agents, name) is not { } agent)
            {
                issues.Add(new ValidationIssue(IssueCodes.AgentNotFound, severity, $"The project has no agent named \"{name}\".", "Pick another agent in the widget, or make this one again.")
                    .AtPath(pathPrefix + path));
            }
            else if (string.IsNullOrWhiteSpace(agent.Assistant))
            {
                issues.Add(new ValidationIssue(IssueCodes.AgentNotFound, severity, $"The agent \"{agent.Name}\" has no assistant.", "Open the agent and pick the assistant it talks through.")
                    .AtPath(pathPrefix + path));
            }
            else
            {
                assistants.Add((path, agent.Assistant.Trim()));
                throughAgents.Add(path);
            }
        }

        issues.AddRange(HelpersWithoutPurpose(workflow, catalog, configuration?.Agents, pathPrefix));
        if (assistants.Count > 0)
        {
            var names = assistants.Select(found => found.Name!).Distinct().ToList();
            var known = await db.Assistants.AsNoTracking().Where(row => names.Contains(row.Name)).Select(row => row.Name).ToListAsync(cancellationToken);
            issues.AddRange(assistants.Where(found => !known.Contains(found.Name!, StringComparer.OrdinalIgnoreCase)).Select(found => new ValidationIssue(
                    IssueCodes.AssistantNotFound,
                    severity,
                    $"This workspace has no assistant named \"{found.Name}\".",
                    "Create it under Assistants, or pick another one in the widget.")
                .AtPath(pathPrefix + found.Path)));
        }

        var texts = Texts(workflow).ToList();
        var shared = (configuration?.Variables ?? []).Select(variable => variable.Name).ToHashSet(ReferenceNames.Comparer);
        texts.AddRange(await CheckRowsAsync());
        var variables = Named(texts, ReferenceSyntax.Variable).Where(found => !shared.Contains(found.Name)).ToList();
        if (variables.Count > 0)
        {
            // A name a widget sets, as Set Variable and Variables do, counts as known: it is set while the workflow runs.
            var set = SetVariables(workflow.Widgets, catalog);
            var names = variables.Select(found => found.Name).Distinct().ToList();
            var known = await db.Variables.AsNoTracking().Where(row => names.Contains(row.Name)).Select(row => row.Name).ToListAsync(cancellationToken);
            issues.AddRange(variables.Where(found => !set.Contains(found.Name) && !known.Contains(found.Name, StringComparer.OrdinalIgnoreCase)).Select(found => ReferenceRules.Missing(ReferenceSyntax.Variable, found.Name, severity)
                .AtPath(pathPrefix + found.Path)));
        }

        var keys = Named(texts, ReferenceSyntax.ApiKey);
        if (keys.Count > 0)
        {
            var names = keys.Select(found => found.Name).Distinct().ToList();
            var known = await db.ApiKeys.AsNoTracking().Where(row => names.Contains(row.Name)).Select(row => row.Name).ToListAsync(cancellationToken);
            issues.AddRange(keys.Where(found => !known.Contains(found.Name, StringComparer.OrdinalIgnoreCase)).Select(found => ReferenceRules.Missing(ReferenceSyntax.ApiKey, found.Name, severity)
                .AtPath(pathPrefix + found.Path)));
        }

        var tools = NamedTools(workflow, catalog, configuration?.Agents).ToList();
        if (tools.Count > 0)
        {
            var names = tools.Select(found => found.Name).Distinct().ToList();
            var known = await db.Tools.AsNoTracking().Where(row => names.Contains(row.Name)).Select(row => row.Name).ToListAsync(cancellationToken);
            issues.AddRange(tools.Where(found => !known.Contains(found.Name, StringComparer.OrdinalIgnoreCase)).Select(found => new ValidationIssue(
                    IssueCodes.ToolNotFound,
                    severity,
                    $"This workspace has no tool named \"{found.Name}\".",
                    "Ask an administrator to add it on the Tools page, or pick another tool.")
                .AtPath(pathPrefix + found.Path)));
        }

        var stores = Named(texts, ReferenceSyntax.Store);
        if (stores.Count > 0)
        {
            var names = stores.Select(found => found.Name).Distinct().ToList();
            var known = await db.DocumentStores.AsNoTracking().Where(row => names.Contains(row.Name)).Select(row => row.Name).ToListAsync(cancellationToken);
            issues.AddRange(stores.Where(found => !known.Contains(found.Name, StringComparer.OrdinalIgnoreCase)).Select(found => ReferenceRules.Missing(ReferenceSyntax.Store, found.Name, severity)
                .AtPath(pathPrefix + found.Path)));
        }

        var ontologies = Named(texts, ReferenceSyntax.Ontology);
        if (ontologies.Count > 0)
        {
            var names = ontologies.Select(found => found.Name).Distinct().ToList();
            var known = await db.Ontologies.AsNoTracking().Where(row => names.Contains(row.Name)).Select(row => row.Name).ToListAsync(cancellationToken);
            issues.AddRange(ontologies.Where(found => !known.Contains(found.Name, StringComparer.OrdinalIgnoreCase)).Select(found => ReferenceRules.Missing(ReferenceSyntax.Ontology, found.Name, severity)
                .AtPath(pathPrefix + found.Path)));
        }

        if (configuration is not null)
        {
            // What a joined table reads through its ontology is held to the same lists.
            var mapped = await OntologySources.FindAsync(workflow, catalog, db, cancellationToken);
            credentials = [.. credentials, .. mapped.Where(use => use.Credential is not null).Select(use => (use.Path, use.Credential))];
            stores = [.. stores, .. mapped.Where(use => use.Store is not null).Select(use => (use.Path, use.Store!))];

            // A connection that names an assistant is held to the assistants' list; any other, to the credentials' list.
            // A template or a file from before assistants were the connections limits them in its credentials' list alone:
            // with no assistants' list beside it, that list still holds them, so such a limit never opens by itself.
            var modelsAllowed = configuration.Assistants ?? configuration.Credentials;
            issues.AddRange(credentials.Where(found => models.Contains(found.Name!) && !ProjectConfiguration.Allows(modelsAllowed, found.Name!))
                .Select(found => NotAllowed(severity, "assistant", found.Name!, pathPrefix + found.Path)));
            issues.AddRange(credentials.Where(found => (data.Contains(found.Name!) || !models.Contains(found.Name!)) && !ProjectConfiguration.Allows(configuration.Credentials, found.Name!))
                .Select(found => NotAllowed(severity, "credential", found.Name!, pathPrefix + found.Path)));
            // An agent's assistant is its model connection, as a widget's connection was before agents: it is held to
            // the same list, so a limit a file set in its credentials' list alone doesn't open when the file is upgraded.
            issues.AddRange(assistants.Where(found => !ProjectConfiguration.Allows(throughAgents.Contains(found.Path) ? modelsAllowed : configuration.Assistants, found.Name!))
                .Select(found => NotAllowed(severity, "assistant", found.Name!, pathPrefix + found.Path)));
            issues.AddRange(stores.Where(found => !ProjectConfiguration.Allows(configuration.Stores, found.Name))
                .Select(found => NotAllowed(severity, "document store", found.Name, pathPrefix + found.Path)));

            // A database that is a file reads it from a store, so the store must be allowed too.
            foreach (var (path, store) in await DatabaseStoresAsync(credentials, db, databases, cancellationToken))
            {
                if (!ProjectConfiguration.Allows(configuration.Stores, store))
                {
                    issues.Add(NotAllowed(severity, "document store", store, pathPrefix + path));
                }
            }
        }

        return issues;

        // A row that takes its value from the project or the workspace needs a variable of that name there (R9.9).
        async Task<IEnumerable<(string Path, string Text)>> CheckRowsAsync()
        {
            var rows = workflow.Widgets.SelectMany((node, i) => catalog.TryGetDescriptor(node.Type, out var descriptor)
                ? descriptor.VariableRows(node.Properties).Take(VariableRow.MaxRows).Select(each => (Path: $"widgets[{i}].properties.{descriptor.VariablesProperty}.{each.Index}", each.Row))
                : []).ToList();
            foreach (var (path, row) in rows.Where(each => each.Row.From == VariableSource.Project && !shared.Contains(each.Row.Name)))
            {
                issues.Add(ReferenceRules.MissingShared(row, severity).AtPath(pathPrefix + path));
            }

            var wanted = rows.Where(each => each.Row.From == VariableSource.Workspace).ToList();
            if (wanted.Count > 0)
            {
                var names = wanted.Select(each => each.Row.Name).Distinct().ToList();
                var known = (await db.Variables.AsNoTracking().Where(row => names.Contains(row.Name) && !row.IsRuntime).Select(row => row.Name).ToListAsync(cancellationToken)).ToHashSet(ReferenceNames.Comparer);
                issues.AddRange(wanted.Where(each => !known.Contains(each.Row.Name))
                    .Select(each => ReferenceRules.MissingShared(each.Row, severity).AtPath(pathPrefix + each.Path)));
            }

            return rows.Where(each => each.Row.From is VariableSource.Here or VariableSource.Run && each.Row.Value is not null).Select(each => (each.Path, each.Row.Value!));
        }
    }

    // The store each database credential the workflow names reads its file from, when its database is a file.
    private static async Task<List<(string Path, string Store)>> DatabaseStoresAsync(
        List<(string Path, string? Name)> credentials, NeuRailDbContext db, DatabaseCredentialKind databases, CancellationToken cancellationToken)
    {
        if (credentials.Count == 0)
        {
            return [];
        }

        var stores = (await DatabaseCredentials.FindAsync(db, credentials.Select(found => found.Name!), cancellationToken))
            .Select(pair => (Name: pair.Key, Store: databases.StoreName(pair.Value)))
            .Where(item => item.Store is not null)
            .ToDictionary(item => item.Name, item => item.Store!, StringComparer.OrdinalIgnoreCase);
        return [.. credentials.Where(found => stores.ContainsKey(found.Name!)).Select(found => (found.Path, stores[found.Name!]))];
    }

    private static ValidationIssue NotAllowed(IssueSeverity severity, string resource, string name, string path) => new ValidationIssue(
            IssueCodes.NotAllowedInProject,
            severity,
            $"This project's Configuration doesn't allow the {resource} \"{name}\".",
            $"Allow it in the project's Configuration, or pick another {resource}.")
        .AtPath(path);

    // Every text a widget's properties hold, with its path, including the values of key/value properties, and the names its
    // results are shown under.
    private static IEnumerable<(string Path, string Text)> Texts(WorkflowDocument workflow)
    {
        for (var i = 0; i < workflow.Widgets.Count; i++)
        {
            if (workflow.Widgets[i].Result is { } result)
            {
                foreach (var name in (result.Outputs?.Values ?? []).Append(result.Name ?? string.Empty))
                {
                    yield return ($"widgets[{i}].result", name);
                }
            }

            if (workflow.Widgets[i].Properties is not { } properties)
            {
                continue;
            }

            foreach (var (id, value) in properties)
            {
                var path = $"widgets[{i}].properties.{id}";
                if (Text(value) is { } text)
                {
                    yield return (path, text);
                }
                else if (value is JsonObject pairs)
                {
                    foreach (var (key, item) in pairs)
                    {
                        if (Text(item) is { } itemText)
                        {
                            yield return ($"{path}.{key}", itemText);
                        }
                    }
                }
            }
        }
    }

    private static List<(string Path, string Name)> Named(IEnumerable<(string Path, string Text)> texts, ReferenceSyntax syntax) =>
        [.. texts.Where(text => syntax.HasReferences(text.Text)).SelectMany(text => syntax.ReferencedNames(text.Text).Select(name => (text.Path, name)))];

    /// <summary>The names of the run variables the nodes set, from each widget's variables marker (DEC-074).</summary>
    /// <param name="nodes">The nodes.</param>
    /// <param name="catalog">The widget catalog.</param>
    /// <returns>The names, ignoring case.</returns>
    public static HashSet<string> SetVariables(IEnumerable<WidgetNode> nodes, IWidgetCatalog catalog) =>
        nodes.SelectMany(node => catalog.TryGetDescriptor(node.Type, out var descriptor) ? descriptor.VariableNames(node.Properties) : [])
            .ToHashSet(ReferenceNames.Comparer);

    /// <summary>Gives every file a workflow names its new id, for example in a duplicated project.</summary>
    /// <param name="workflow">The workflow.</param>
    /// <param name="catalog">The widget catalog, to know which properties are files.</param>
    /// <param name="newIds">The new id of each old id; ids not in it stay.</param>
    /// <returns>The workflow with its file references changed.</returns>
    public static WorkflowDocument ReplaceFiles(WorkflowDocument workflow, IWidgetCatalog catalog, IReadOnlyDictionary<string, string> newIds) =>
        MapFiles(workflow, catalog, (properties, id) =>
        {
            if (properties[id] is JsonObject file && Text(file["id"]) is { } old && newIds.TryGetValue(old, out var replacement))
            {
                file["id"] = replacement;
            }
        });

    /// <summary>Clears every file a workflow names, for a template, which carries no files (R1.42).</summary>
    /// <param name="workflow">The workflow.</param>
    /// <param name="catalog">The widget catalog, to know which properties are files.</param>
    /// <returns>The workflow without file references.</returns>
    public static WorkflowDocument RemoveFiles(WorkflowDocument workflow, IWidgetCatalog catalog) =>
        MapFiles(workflow, catalog, (properties, id) => properties.Remove(id));

    // Changes each widget's file properties on a copy of its properties.
    private static WorkflowDocument MapFiles(WorkflowDocument workflow, IWidgetCatalog catalog, Action<JsonObject, string> change)
    {
        var fileProperties = workflow.Widgets
            .Select(node => catalog.TryGetDescriptor(node.Type, out var descriptor)
                ? descriptor.Properties.Where(property => property.Editor == Editors.File).Select(property => property.Id).ToHashSet(StringComparer.Ordinal)
                : [])
            .ToList();
        return workflow with
        {
            Widgets = [.. workflow.Widgets.Select((node, i) =>
            {
                if (node.Properties is null || fileProperties[i].Count == 0)
                {
                    return node;
                }

                var properties = (JsonObject)node.Properties.DeepClone();
                foreach (var id in fileProperties[i])
                {
                    change(properties, id);
                }

                return node with { Properties = properties };
            })],
        };
    }

    /// <summary>Every tool the workflow's widgets name (<see cref="Core.Descriptors.WidgetDescriptor.NamedTools(JsonObject?, IReadOnlyList{AgentDefinition}?)"/>), with its path in the workflow.</summary>
    /// <param name="workflow">The workflow.</param>
    /// <param name="catalog">The widget catalog.</param>
    /// <returns>The path and the name of each.</returns>
    /// <param name="agents">The project's agents, whose tools count as their widgets' (DEC-172).</param>
    internal static IEnumerable<(string Path, string Name)> NamedTools(WorkflowDocument workflow, IWidgetCatalog catalog, IReadOnlyList<AgentDefinition>? agents = null) => workflow.Widgets
        .SelectMany((node, i) => catalog.TryGetDescriptor(node.Type, out var descriptor)
            ? descriptor.NamedTools(node.Properties, agents).Select(tool => ($"widgets[{i}].properties.{tool.Path}", tool.Name))
            : []);

    /// <summary>Every agent the workflow's widgets name, with its path in the workflow.</summary>
    /// <param name="workflow">The workflow.</param>
    /// <param name="catalog">The widget catalog.</param>
    /// <returns>The path and the name of each.</returns>
    internal static IEnumerable<(string Path, string Name)> NamedAgents(WorkflowDocument workflow, IWidgetCatalog catalog) => workflow.Widgets
        .SelectMany((node, i) => catalog.TryGetDescriptor(node.Type, out var descriptor)
            ? descriptor.NamedAgents(node.Properties).Select(agent => ($"widgets[{i}].properties.{agent.PropertyId}", agent.Name))
            : []);

    // A lead sees each helper of its frame by its name and what it is for (DEC-145); a helper that names an agent is
    // for what the agent is for (DEC-172), so an agent that says nothing leaves the lead with the name alone.
    private static IEnumerable<ValidationIssue> HelpersWithoutPurpose(WorkflowDocument workflow, IWidgetCatalog catalog, IReadOnlyList<AgentDefinition>? agents, string pathPrefix)
    {
        var linked = NeuRail.Engine.AgentLinks.Of(workflow, catalog);
        foreach (var frame in workflow.Frames ?? [])
        {
            if (workflow.Widgets.FirstOrDefault(node => node.Id == frame.Owner) is not { } owner
                || !catalog.TryGetDescriptor(owner.Type, out var lead) || lead.Frame is not { CallsHelpers: true })
            {
                continue;
            }

            for (var i = 0; i < workflow.Widgets.Count; i++)
            {
                var member = workflow.Widgets[i];
                if (!frame.Widgets.Contains(member.Id) || !catalog.TryGetDescriptor(member.Type, out var descriptor))
                {
                    continue;
                }

                // The agent the helper names, or the one linked to it, as a Hub's is (DEC-173): shown where it is named.
                var named = descriptor.NamedAgents(member.Properties).Select(each => (each.Name, Path: $"widgets[{i}].properties.{each.PropertyId}"))
                    .Concat((linked.GetValueOrDefault(member.Id) ?? []).Select(each => (each.Name, Path: $"widgets[{workflow.Widgets.ToList().FindIndex(node => node.Id == each.WidgetId)}].properties.{each.PropertyId}")));
                foreach (var (name, path) in named)
                {
                    if (AgentDefinition.Find(agents, name) is { } agent && string.IsNullOrWhiteSpace(agent.Purpose))
                    {
                        yield return ValidationIssue.Warning(
                                IssueCodes.InvalidFrame,
                                $"{owner.Label ?? lead.Name} doesn't know what {member.Label ?? descriptor.Name} is for: it sees only the name.",
                                $"Open the agent \"{agent.Name}\" and say what it is for, and what to ask it.")
                            .AtPath($"{pathPrefix}{path}");
                    }
                }
            }
        }
    }

    internal static string? Text(JsonNode? node) =>
        node?.GetValueKind() == System.Text.Json.JsonValueKind.String ? node.GetValue<string>() : null;

    private static IEnumerable<(string Path, JsonNode Value)> Find(WorkflowDocument workflow, IWidgetCatalog catalog, string editor)
    {
        for (var i = 0; i < workflow.Widgets.Count; i++)
        {
            var node = workflow.Widgets[i];
            if (node.Properties is null || !catalog.TryGetDescriptor(node.Type, out var descriptor))
            {
                continue;
            }

            foreach (var property in descriptor.Properties.Where(property => property.Editor == editor))
            {
                if (node.Properties[property.Id] is { } value)
                {
                    yield return ($"widgets[{i}].properties.{property.Id}", value);
                }
            }
        }
    }
}
