using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Catalog;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Network;
using NeuRail.Infrastructure.Ontologies;
using NeuRail.Infrastructure.Readiness;
using NeuRail.Infrastructure.Tools;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>
/// The checks a run passes before it starts, besides <see cref="WorkflowReferences"/>:
/// <list type="bullet">
/// <item>tools (DEC-033): turned on (FCH5011) and confirmed by the project as they are now (FCH5010); the confirmed
/// ones are allowed in the request's <see cref="ToolRunGate"/>, so nothing else runs;</item>
/// <item>store sensitivity (R1.55, DEC-048): content from a Confidential store, and everything computed from it, goes
/// only to local credentials and assistants, local hosts, Confidential stores and tools kept off the network (FCH5009).
/// Content travels along links, and also without one: through <c>steps.</c> in an Expression and through the run
/// variables a Set Variable sets.</item>
/// </list>
/// </summary>
internal static class RunGuards
{
    /// <summary>
    /// Query properties (C4, DEC-075): each property whose type is <see cref="QueryText"/> passes
    /// <see cref="QueryGuard"/> in the dialect of the widget's database credential, on Check and before a run, with the
    /// same rule the read itself applies (FCH7401–FCH7413 errors, FCH7501–FCH7506 warnings). Its fills are checked as
    /// the parameters the engine binds, so <c>{{item}}</c> in a name is refused here too (FCH7410).
    /// </summary>
    /// <param name="workflow">The workflow.</param>
    /// <param name="catalog">The widget catalog, which says which properties are queries.</param>
    /// <param name="db">The workspace-scoped database, for each credential's engine.</param>
    /// <param name="databases">The database credential kind, which knows each engine's dialect.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The issues, at the query property's path.</returns>
    public static async Task<List<ValidationIssue>> QueriesAsync(
        WorkflowDocument workflow, IWidgetCatalog catalog, NeuRailDbContext db, DatabaseCredentialKind databases, CancellationToken cancellationToken)
    {
        var queries = new List<(string Path, string Text, string? Credential, string? Ontology)>();
        for (var i = 0; i < workflow.Widgets.Count; i++)
        {
            var found = Find(workflow.Widgets[i], catalog).ToList();
            var credential = found.Where(each => each.Property.Editor == Editors.Credential).Select(each => Text(each.Value)?.Trim()).FirstOrDefault(name => name is { Length: > 0 });
            var ontology = found.Select(each => OntologyReference.TryParse(Text(each.Value)?.Trim(), out var reference) ? reference!.Name : null).FirstOrDefault(name => name is not null);
            queries.AddRange(found
                .Where(each => each.Property.ValueType == QueryText.ValueType && Text(each.Value) is { } text && !string.IsNullOrWhiteSpace(text))
                .Select(each => ($"widgets[{i}].properties.{each.Property.Id}", Text(each.Value)!, credential, ontology)));
        }

        if (queries.Count == 0)
        {
            return [];
        }

        var credentials = await DatabaseCredentials.FindAsync(db, queries.Select(query => query.Credential).OfType<string>(), cancellationToken);
        // An ontology that doesn't exist or doesn't read is reported by the references check, and the read refuses it.
        var ontologyNames = queries.Select(query => query.Ontology).OfType<string>().Distinct().ToList();
        var ontologies = new Dictionary<string, OntologyDocument>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in await db.Ontologies.AsNoTracking().Where(row => ontologyNames.Contains(row.Name)).Select(row => new { row.Name, row.Document, row.Format }).ToListAsync(cancellationToken))
        {
            if (OntologySerializer.Read(row.Document, row.Format).Document is { } document)
            {
                ontologies[row.Name] = await WorkspaceOntologies.LaidAsync(db, document, cancellationToken);
            }
        }

        var issues = new List<ValidationIssue>();
        foreach (var (path, text, credential, ontology) in queries)
        {
            // An unknown or missing credential is reported by the references check; the read refuses it too.
            if (credential is null || !credentials.TryGetValue(credential, out var values) || databases.DialectOf(values) is not { } dialect)
            {
                continue;
            }

            var query = QueryTemplate.Parameterize(text);
            if (query.Problem is { } problem)
            {
                issues.Add(problem.AtPath(path));
                continue;
            }

            var rules = ontology is not null && ontologies.TryGetValue(ontology, out var document) ? [new OntologyQueryRule(document, credential)] : Array.Empty<IQueryGuardRule>();
            issues.AddRange(QueryGuard.Check(query.Text, dialect, new QueryGuardOptions { RowsCapped = true, Rules = rules }).Select(issue => issue.AtPath(path)));
        }

        return issues;
    }

    /// <summary>
    /// The settings someone chose that the model behind them doesn't take, today a temperature for Claude (R7.2, DEC-137):
    /// it isn't sent, and Check says so, once per widget. A widget's default isn't a choice, so it says nothing.
    /// </summary>
    /// <param name="workflow">The workflow.</param>
    /// <param name="catalog">The widget catalog.</param>
    /// <param name="connections">The workspace's assistants, whose providers know what their models take.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <param name="agents">The project's agents, whose creativity is a temperature (DEC-172).</param>
    /// <returns>Advice only; it never stops a run.</returns>
    public static async Task<List<ValidationIssue>> UnusedSettingsAsync(
        WorkflowDocument workflow, IWidgetCatalog catalog, ModelConnections connections, CancellationToken cancellationToken, IReadOnlyList<AgentDefinition>? agents = null)
    {
        var without = (await connections.ListAsync(cancellationToken)).Values
            .Where(assistant => assistant.Provider is { TakesTemperature: false })
            .ToDictionary(assistant => assistant.Name, StringComparer.OrdinalIgnoreCase);
        if (without.Count == 0)
        {
            return [];
        }

        var issues = new List<ValidationIssue>();
        for (var i = 0; i < workflow.Widgets.Count; i++)
        {
            var found = Find(workflow.Widgets[i], catalog).ToList();
            foreach (var (property, value) in found)
            {
                var name = Text(value)?.Trim() ?? string.Empty;
                if (property.Editor == Editors.Credential && without.TryGetValue(name, out var assistant)
                    && found.FirstOrDefault(each => each.Property.Id == TemperatureProperty) is { Property: { } temperature, Value: { } set }
                    && !JsonNode.DeepEquals(set, temperature.Default))
                {
                    issues.Add(NotSent($"{assistant.Provider!.Name} takes no temperature, so the one set here isn't sent.", temperature.Id));
                }
                else if (property.Editor == Editors.Assistant && without.TryGetValue(name, out assistant) && assistant.Temperature is not null)
                {
                    issues.Add(NotSent($"{assistant.Provider!.Name} takes no temperature, so the one the assistant \"{assistant.Name}\" sets isn't sent.", property.Id));
                }
                else if (property.Editor == Editors.Agent && AgentDefinition.Find(agents, name) is { Temperature: not null, Assistant: { } through } agent
                    && without.TryGetValue(through.Trim(), out assistant))
                {
                    issues.Add(NotSent($"{assistant.Provider!.Name} takes no temperature, so the creativity the agent \"{agent.Name}\" sets isn't sent.", property.Id));
                }
            }

            ValidationIssue NotSent(string message, string property) =>
                ValidationIssue.Info(IssueCodes.InvalidPropertyValue, message, "Clear it, and say in the prompt how free or strict the answer should be.")
                    .AtPath($"widgets[{i}].properties.{property}");
        }

        return issues;
    }

    // The property of the widgets that call a model (ModelWidgetBase).
    private const string TemperatureProperty = "temperature";

    /// <summary>Checks the workflow's tools and allows the confirmed ones.</summary>
    /// <param name="workflow">The workflow.</param>
    /// <param name="catalog">The widget catalog.</param>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="projectId">The project that runs it.</param>
    /// <param name="options">The tool settings.</param>
    /// <param name="gate">The request's gate, which receives the confirmed tools.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <param name="agents">The project's agents, whose tools are their widgets' (DEC-172).</param>
    /// <returns>The issues.</returns>
    public static async Task<List<ValidationIssue>> ToolsAsync(
        WorkflowDocument workflow, IWidgetCatalog catalog, NeuRailDbContext db, Guid projectId, ToolOptions options, ToolRunGate gate, CancellationToken cancellationToken, IReadOnlyList<AgentDefinition>? agents = null)
    {
        var uses = WorkflowReferences.NamedTools(workflow, catalog, agents).ToList();
        if (uses.Count == 0)
        {
            return [];
        }

        if (!options.Enabled)
        {
            return [.. uses.Select(found => ValidationIssue.Error(
                    IssueCodes.ToolsDisabled,
                    "Tools are turned off on this server.",
                    "Ask an administrator to turn tools on; until then, remove the tools from the workflow to run the rest.")
                .AtPath(found.Path))];
        }

        var names = uses.Select(found => found.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var tools = await db.Tools.AsNoTracking().Where(tool => names.Contains(tool.Name)).ToListAsync(cancellationToken);
        var toolIds = tools.Select(tool => tool.Id).ToList();
        var confirmed = await db.ToolConfirmations.AsNoTracking()
            .Where(row => row.ProjectId == projectId && toolIds.Contains(row.ToolId))
            .Select(row => new { row.ToolId, row.ScriptHash })
            .ToListAsync(cancellationToken);
        var issues = new List<ValidationIssue>();
        foreach (var tool in tools)
        {
            // The hash is computed again, so a row changed outside the API can't pass as confirmed.
            var hash = ToolDeclarations.Hash(tool);
            if (confirmed.Any(row => row.ToolId == tool.Id && row.ScriptHash == hash))
            {
                gate.Allow(tool.Id, hash);
                continue;
            }

            issues.AddRange(uses.Where(found => string.Equals(found.Name, tool.Name, StringComparison.OrdinalIgnoreCase)).Select(found => ValidationIssue.Error(
                    IssueCodes.ToolNotConfirmed,
                    $"This project hasn't confirmed the tool {tool.Name}{(confirmed.Any(row => row.ToolId == tool.Id) ? " since it changed" : string.Empty)}.",
                    "Read the tool's script and confirm it when NeuRail asks, then run again.")
                .AtPath(found.Path)));
        }

        return issues;
    }

    /// <summary>Finds where content from a Confidential store would leave the machine or its network.</summary>
    /// <param name="workflow">The workflow.</param>
    /// <param name="catalog">The widget catalog.</param>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="credentials">The credential service, which knows which database connections are local.</param>
    /// <param name="connections">The workspace's assistants, which know whether they are local.</param>
    /// <param name="databases">The database credential kind, which knows which store a database's file is in.</param>
    /// <param name="configuration">The project's Configuration, for its default assistant.</param>
    /// <param name="environment">The server's components: a tool without network permission counts as one with network
    /// where the server can't keep it off the network.</param>
    /// <param name="severity">Error on a run.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>One issue per property that would send confidential content outside.</returns>
    public static async Task<List<ValidationIssue>> ConfidentialAsync(
        WorkflowDocument workflow, IWidgetCatalog catalog, NeuRailDbContext db, CredentialService credentials, ModelConnections connections, DatabaseCredentialKind databases, ProjectConfiguration? configuration,
        EnvironmentDetector environment, IssueSeverity severity, CancellationToken cancellationToken)
    {
        // A database that is a file in a store reads that store, so the store's label travels with it.
        var summaries = await credentials.ListAsync(cancellationToken);
        var databaseStores = summaries
            .Where(summary => summary.Kind == DatabaseCredentialKind.KindId)
            .Select(summary => (summary.Name, Store: databases.StoreName(DatabaseCredentials.WithoutSecrets(summary.Settings))))
            .Where(item => item.Store is not null)
            .ToDictionary(item => item.Name, item => item.Store!, StringComparer.OrdinalIgnoreCase);
        IEnumerable<string> StoresOf(PropertyDescriptor property, JsonNode? value) => property.Editor switch
        {
            Editors.Store when Text(value) is { } text && ReferenceSyntax.Store.HasReferences(text) => ReferenceSyntax.Store.ReferencedNames(text),
            Editors.Credential when Text(value)?.Trim() is { Length: > 0 } name && databaseStores.TryGetValue(name, out var store) => [store],
            _ => [],
        };

        // A joined table reads what its ontology names, though no field of its widget does.
        var mapped = (await OntologySources.FindAsync(workflow, catalog, db, cancellationToken))
            .Select(use => (use.WidgetId, Store: use.Store ?? databaseStores.GetValueOrDefault(use.Credential!)))
            .Where(use => use.Store is not null)
            .ToLookup(use => use.WidgetId, use => use.Store!, StringComparer.Ordinal);
        IEnumerable<string> StoresOfNode(WidgetNode node) => Find(node, catalog).SelectMany(found => StoresOf(found.Property, found.Value)).Concat(mapped[node.Id]);

        var storeNames = workflow.Widgets.SelectMany(StoresOfNode)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (storeNames.Count == 0)
        {
            return [];
        }

        var labels = await db.DocumentStores.AsNoTracking()
            .Where(store => storeNames.Contains(store.Name))
            .Select(store => new { store.Name, store.Sensitivity })
            .ToListAsync(cancellationToken);
        var confidential = labels.Where(store => store.Sensitivity == Core.Data.Sensitivity.Confidential).Select(store => store.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (confidential.Count == 0)
        {
            return [];
        }

        // Every widget that names a Confidential store is a source (also one that only writes to it: safe by default),
        // and everything downstream of a source carries its content.
        var sources = workflow.Widgets.Where(node => StoresOfNode(node).Any(confidential.Contains)).Select(node => node.Id).ToList();
        var tainted = Tainted(workflow, catalog, sources);

        var assistants = await connections.ListAsync(cancellationToken);
        var tools = await db.Tools.AsNoTracking().Select(tool => new { tool.Name, tool.AllowNetwork }).ToListAsync(cancellationToken);
        var isolated = await environment.FindAsync(EnvironmentDetector.NetworkIsolation, cancellationToken) is { Found: true };

        // A connection names an assistant or a database; where one name is both, both must be local.
        bool LocalAssistant(string? name) => name is not null && assistants.TryGetValue(name, out var assistant) && assistant.IsLocal;
        bool LocalConnection(string name) =>
            (summaries.FirstOrDefault(summary => string.Equals(summary.Name, name, StringComparison.OrdinalIgnoreCase)), assistants.GetValueOrDefault(name)) switch
            {
                (null, null) => false,
                (var database, var assistant) => database is not { IsLocal: false } && assistant is not { IsLocal: false },
            };

        var issues = new List<ValidationIssue>();
        var linkedAgents = NeuRail.Engine.AgentLinks.Of(workflow, catalog);
        for (var i = 0; i < workflow.Widgets.Count; i++)
        {
            var node = workflow.Widgets[i];
            if (!tainted.Contains(node.Id) || !catalog.TryGetDescriptor(node.Type, out var descriptor))
            {
                continue;
            }

            // An agent that reaches the widget through a Hub gets what the widget gets (DEC-173): its assistant and its
            // tools are ways out, shown where the agent is named.
            foreach (var reaching in NeuRail.Engine.AgentLinks.WorksAt(workflow, node, descriptor) ? linkedAgents.GetValueOrDefault(node.Id) ?? [] : [])
            {
                if (AgentDefinition.Find(configuration?.Agents, reaching.Name) is not { } agent)
                {
                    continue;
                }

                var named = $"widgets[{workflow.Widgets.ToList().FindIndex(each => each.Id == reaching.WidgetId)}].properties.{reaching.PropertyId}";
                if (!LocalAssistant(agent.Assistant?.Trim()))
                {
                    issues.Add(Outside(node, descriptor, named, $"the agent \"{agent.Name}\", whose assistant \"{agent.Assistant?.Trim()}\" isn't local"));
                }

                var open = (agent.Tools ?? [])
                    .Select(tool => tool.Trim())
                    .Select(name => (Name: name, Tool: tools.FirstOrDefault(tool => string.Equals(tool.Name, name, StringComparison.OrdinalIgnoreCase))))
                    .Where(each => each.Tool is not null && (each.Tool.AllowNetwork || !isolated));
                foreach (var (name, tool) in open)
                {
                    issues.Add(Outside(node, descriptor, named, tool!.AllowNetwork
                        ? $"the tool \"{name}\" of the agent \"{agent.Name}\", which may use the network"
                        : $"the tool \"{name}\" of the agent \"{agent.Name}\", which this server can't keep off the network"));
                }
            }

            foreach (var named in descriptor.NamedTools(node.Properties, configuration?.Agents))
            {
                var name = named.Name.Trim();
                if (tools.FirstOrDefault(tool => string.Equals(tool.Name, name, StringComparison.OrdinalIgnoreCase)) is { } tool && (tool.AllowNetwork || !isolated))
                {
                    issues.Add(Outside(node, descriptor, $"widgets[{i}].properties.{named.Path}", tool.AllowNetwork
                        ? $"the tool \"{name}\", which may use the network"
                        : $"the tool \"{name}\", which this server can't keep off the network"));
                }
            }

            foreach (var property in descriptor.Properties)
            {
                var value = Text(node.Properties?[property.Id])?.Trim();
                var path = $"widgets[{i}].properties.{property.Id}";
                string? outside = property.Editor switch
                {
                    Editors.Credential when value is { Length: > 0 } && !LocalConnection(value) => $"the connection \"{value}\", which isn't local",
                    Editors.Assistant when (value is { Length: > 0 } ? value : configuration?.DefaultAssistant) is { Length: > 0 } assistantName
                        && !LocalAssistant(assistantName)
                        => $"the assistant \"{assistantName}\", which isn't local",

                    // An agent sends what its widget gets to its assistant (DEC-172); one the project doesn't have can't run.
                    Editors.Agent when value is { Length: > 0 } && AgentDefinition.Find(configuration?.Agents, value) is { } agent && !LocalAssistant(agent.Assistant?.Trim())
                        => $"the agent \"{agent.Name}\", whose assistant \"{agent.Assistant?.Trim()}\" isn't local",
                    Editors.Store when value is { Length: > 0 } && ReferenceSyntax.Store.HasReferences(value)
                        && ReferenceSyntax.Store.ReferencedNames(value).Where(name => !confidential.Contains(name) && labels.Any(store => string.Equals(store.Name, name, StringComparison.OrdinalIgnoreCase))).ToList() is { Count: > 0 } open
                        => $"the store {string.Join(", ", open)}, which isn't labelled Confidential",
                    _ when IsTargetHost(descriptor, property) && !IsLocalUrl(value) => $"\"{value}\", which isn't a local address",
                    _ => null,
                };
                if (outside is not null)
                {
                    issues.Add(Outside(node, descriptor, path, outside));
                }
            }
        }

        return issues;

        ValidationIssue Outside(WidgetNode node, WidgetDescriptor descriptor, string path, string to) => new ValidationIssue(
                IssueCodes.ConfidentialToExternal,
                severity,
                $"{Label(node, descriptor)} would send content from the Confidential store {string.Join(", ", confidential.Order(StringComparer.OrdinalIgnoreCase))} to {to}.",
                "Use a local credential or assistant (Ollama, or one on a private address), or relabel the store if its content isn't confidential.")
            .AtPath(path);
    }

    // The widgets that carry confidential content: downstream of a source by links, and also any widget whose Expression
    // reads a carrying step (steps.<id or label>) or whose text reads a run variable a carrying Set Variable sets, and so
    // on until nothing more is reached.
    private static HashSet<string> Tainted(WorkflowDocument workflow, IWidgetCatalog catalog, IEnumerable<string> sources)
    {
        var tainted = Downstream(workflow, sources);
        while (true)
        {
            var carriers = workflow.Widgets.Where(node => tainted.Contains(node.Id)).ToList();
            var steps = carriers.SelectMany(node => string.IsNullOrWhiteSpace(node.Label) ? [node.Id] : new[] { node.Id, node.Label! }).ToList();
            var variables = WorkflowReferences.SetVariables(carriers, catalog);
            var more = workflow.Widgets
                .Where(node => !tainted.Contains(node.Id) && Find(node, catalog).Any(found => Reads(found.Property, found.Value, steps, variables)))
                .Select(node => node.Id)
                .ToList();
            if (more.Count == 0)
            {
                return tainted;
            }

            tainted = Downstream(workflow, tainted.Concat(more));
        }
    }

    private static bool Reads(PropertyDescriptor property, JsonNode value, List<string> steps, HashSet<string> variables) =>
        Strings(value).Any(text =>
            (property.Editor == Editors.Expression && steps.Any(step => text.Contains("steps." + step, StringComparison.OrdinalIgnoreCase)))
            || (variables.Count > 0 && ReferenceSyntax.Variable.HasReferences(text) && ReferenceSyntax.Variable.ReferencedNames(text).Any(variables.Contains)));

    private static IEnumerable<string> Strings(JsonNode? node) => node switch
    {
        JsonObject values => values.SelectMany(pair => Strings(pair.Value)),
        JsonArray items => items.SelectMany(Strings),
        JsonValue when Text(node) is { } text => [text],
        _ => [],
    };

    private static HashSet<string> Downstream(WorkflowDocument workflow, IEnumerable<string> sources)
    {
        var reached = new HashSet<string>(sources, StringComparer.Ordinal);
        var queue = new Queue<string>(reached);
        while (queue.Count > 0)
        {
            var from = queue.Dequeue();
            // Links carry content, the loop-back into a For Each among them; a frame's owner also hands every widget
            // inside its frame the current item ({{item}}, item), linked or not (DEC-074).
            var next = workflow.Links.Where(link => WidgetOf(link.From) == from).Select(link => WidgetOf(link.To))
                .Concat(workflow.Frames?.Where(frame => frame.Owner == from).SelectMany(frame => frame.Widgets) ?? []);
            foreach (var to in next)
            {
                if (reached.Add(to))
                {
                    queue.Enqueue(to);
                }
            }
        }

        return reached;
    }

    private static string WidgetOf(string port) => port.Contains('.', StringComparison.Ordinal) ? port[..port.IndexOf('.', StringComparison.Ordinal)] : port;

    // A property another property names as the host it sends to, such as HTTP Request's URL.
    private static bool IsTargetHost(WidgetDescriptor descriptor, PropertyDescriptor property) =>
        descriptor.Properties.Any(other => other.TargetHostProperty == property.Id);

    // Only an address that is plainly on this machine or a private network counts as local; anything else, references
    // included, counts as outside.
    internal static bool IsLocalUrl(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var url))
        {
            return false;
        }

        var host = url.IdnHost.ToLowerInvariant().TrimEnd('.');
        return host == "localhost" || host.EndsWith(".localhost", StringComparison.Ordinal)
            || (IPAddress.TryParse(host.Trim('[', ']'), out var address) && OutboundRequestGuard.IsLocalAddress(address));
    }

    private static string Label(WidgetNode node, WidgetDescriptor descriptor) => string.IsNullOrWhiteSpace(node.Label) ? descriptor.Name : node.Label!;

    private static string? Text(JsonNode? node) => node?.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : null;

    private static IEnumerable<(PropertyDescriptor Property, JsonNode Value)> Find(WidgetNode node, IWidgetCatalog catalog)
    {
        if (node.Properties is null || !catalog.TryGetDescriptor(node.Type, out var descriptor))
        {
            yield break;
        }

        foreach (var property in descriptor.Properties)
        {
            if (node.Properties[property.Id] is { } value)
            {
                yield return (property, value);
            }
        }
    }
}
