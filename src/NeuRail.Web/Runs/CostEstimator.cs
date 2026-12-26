using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Widgets;
using NeuRail.Engine;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Runs;

/// <summary>
/// Check's cost estimate (R1.58): how many steps call a model, how many of them go to a provider that isn't local,
/// and about how many tokens they read and write. Tokens come from the workflow's last whole, successful run when there
/// is one, else from the output limits the design sets. There are no prices: they change, and local models cost
/// nothing (owner, 2026-12-13).
/// </summary>
/// <param name="db">The workspace-scoped database.</param>
/// <param name="catalog">The widget catalog.</param>
/// <param name="connections">The workspace's assistants, which know whether they are local.</param>
/// <param name="kinds">The credential kinds, which know whether a credential is an assistant's or, say, a database's.</param>
internal sealed class CostEstimator(NeuRailDbContext db, IWidgetCatalog catalog, ModelConnections connections, CredentialKindRegistry kinds)
{
    /// <summary>Characters per token, a common rule of thumb for English text.</summary>
    public const int CharactersPerToken = 4;

    private const string MaxOutputTokensProperty = "maxOutputTokens";
    private const string MaxRoundsProperty = "maxRounds";
    private const string MaxStepsProperty = "maxSteps";
    private const string MaxTokensProperty = "maxTokens";

    /// <summary>Estimates a run of the workflow.</summary>
    /// <param name="projectId">The project.</param>
    /// <param name="workflow">The workflow as it is on the canvas.</param>
    /// <param name="configuration">The project's Configuration, for its agents.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>The estimate.</returns>
    public async Task<CostEstimateDto> EstimateAsync(Guid projectId, WorkflowDocument workflow, ProjectConfiguration? configuration, CancellationToken cancellationToken)
    {
        // A model step is one with a connection or assistant field; both name an assistant, which decides where it goes.
        var steps = new List<(string Id, string? Credential, long? MaxOutputTokens, int Calls)>();
        var leads = Leads(workflow, catalog);
        var rounds = Rounds(workflow, catalog);
        var assistants = await connections.ListAsync(cancellationToken);
        var linked = AgentLinks.Of(workflow, catalog);

        // A credential that is no assistant, such as a database connection, reads its source and asks no model.
        var plain = (await db.Credentials.AsNoTracking().Select(row => new { row.Name, row.Kind }).ToListAsync(cancellationToken))
            .Where(row => kinds.Find(row.Kind) is not { IsAssistant: true })
            .Select(row => row.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var node in workflow.Widgets)
        {
            if (!catalog.TryGetDescriptor(node.Type, out var descriptor))
            {
                continue;
            }

            // An agent that reaches a widget through a Hub works there (DEC-173): at an output that takes the Hub, and at
            // the Hub when its answer is linked.
            var reaching = AgentLinks.WorksAt(workflow, node, descriptor)
                ? (linked.GetValueOrDefault(node.Id) ?? []).Select(each => AgentDefinition.Find(configuration?.Agents, each.Name)).FirstOrDefault(found => found is not null)
                : null;
            if (reaching is null && !descriptor.Properties.Any(property => property.Editor is Editors.Credential or Editors.Assistant or Editors.Agent))
            {
                continue;
            }

            // A widget that names an agent talks through the agent's assistant, within the agent's limits (DEC-172).
            // With no agent chosen it calls no model, or Check stops the run before it does. An Agent card names an
            // agent only to give it on: it calls no model.
            if (reaching is not null || descriptor.Properties.Any(property => property.Editor == Editors.Agent))
            {
                var givesItOn = descriptor.Outputs.Any(port => port.DataType == Core.Data.BuiltInDataTypes.Agent.Id);
                if ((reaching ?? (givesItOn ? null : descriptor.NamedAgents(node.Properties).Select(named => AgentDefinition.Find(configuration?.Agents, named.Name)).FirstOrDefault(found => found is not null))) is not { } agent)
                {
                    continue;
                }

                var through = string.IsNullOrWhiteSpace(agent.Assistant) ? null : assistants.GetValueOrDefault(agent.Assistant.Trim());
                var turns = agent.HasTools ? agent.Steps + 1 : Calls(node, descriptor);
                var own = agent.HasTools ? agent.Tokens : Budget(node, descriptor);
                long? written = agent.MaxOutputTokens is { } each ? Math.Min((long)each * turns, own ?? long.MaxValue) : own;
                steps.Add((node.Id, through?.Name ?? agent.Assistant?.Trim(), leads.ContainsValue(node.Id) ? own : leads.ContainsKey(node.Id) ? null : written, turns));
                continue;
            }

            var credential = descriptor.Properties.Where(property => property.Editor == Editors.Credential).Select(property => Text(node.Properties?[property.Id])).FirstOrDefault(text => text is { Length: > 0 });
            var chosen = descriptor.Properties.Where(property => property.Editor == Editors.Assistant).Select(property => Text(node.Properties?[property.Id])).FirstOrDefault(text => text is { Length: > 0 });
            if (chosen is null && (credential is null || plain.Contains(credential)))
            {
                // A widget with none chosen calls no model: Repeat Until stopping on an expression, Audio with the
                // local voice, Data Table reading a file. Neither does one whose credential is a database connection.
                continue;
            }

            var assistant = assistants.GetValueOrDefault(chosen ?? credential!);
            var calls = Calls(node, descriptor);
            var perCall = assistant is not null ? assistant.MaxOutputTokens : Number(node.Properties?[MaxOutputTokensProperty]);

            // A step with a token budget of its own (R7.5) can't write more than that, however often it calls.
            var budget = Budget(node, descriptor);
            long? output = perCall is { } limit ? Math.Min((long)limit * calls, budget ?? long.MaxValue) : budget;
            if (leads.ContainsValue(node.Id))
            {
                // A lead's budget is for its helpers too (DEC-145), so its own limits say nothing about the whole.
                output = budget;
            }
            else if (leads.ContainsKey(node.Id))
            {
                output = null;
            }

            steps.Add((node.Id, assistant is not null ? assistant.Name : credential, output, calls));
        }

        bool IsOutside(string? credential) => credential is { } name && assistants.GetValueOrDefault(name) is not { IsLocal: true };

        // Each request of a helper takes one step of its lead: a task given, or a call it made. So all helpers of a lead
        // together make at most as many requests as it has steps; they count on one that isn't local, when there is one.
        foreach (var team in steps.Where(step => leads.ContainsKey(step.Id)).GroupBy(step => leads[step.Id]).ToList())
        {
            var busiest = team.OrderByDescending(step => IsOutside(step.Credential)).First().Id;
            var shared = steps.Where(step => step.Id == team.Key).Select(step => step.Calls - 1).FirstOrDefault(1);
            steps = [.. steps.Select(step => leads.GetValueOrDefault(step.Id) != team.Key ? step : step with { Calls = step.Id == busiest ? shared : 0 })];
        }

        var outside = steps.Where(step => IsOutside(step.Credential)).ToList();
        if (steps.Count == 0)
        {
            return new CostEstimateDto(0, 0, 0, 0, null);
        }

        // A repeat frame's steps (R3.2) run up to its maximum rounds in a final run and once in a draft (R3.20).
        var draftCalls = steps.Sum(step => step.Calls);
        var external = outside.Sum(step => step.Calls);
        var finalCalls = steps.Sum(step => step.Calls * rounds.GetValueOrDefault(step.Id, 1));
        var finalExternal = outside.Sum(step => step.Calls * rounds.GetValueOrDefault(step.Id, 1));

        var last = await db.Runs.AsNoTracking()
            .Where(run => run.ProjectId == projectId && run.WorkflowId == workflow.Id && run.TargetWidgetId == null && run.Status == RunRecordStatus.Succeeded)
            .OrderByDescending(run => run.StartedAt)
            .Select(run => new { run.StartedAt, run.Events })
            .FirstOrDefaultAsync(cancellationToken);
        if (last is not null && FromRun(last.Events, steps.Select(step => step.Id).ToHashSet(StringComparer.Ordinal)) is { } measured)
        {
            // The stored run measured what its rounds really took; a draft takes about the share of one round each.
            var at = DateTime.SpecifyKind(last.StartedAt, DateTimeKind.Utc);
            return new CostEstimateDto(finalCalls, finalExternal, measured.Input, measured.Output, at)
            {
                Draft = finalCalls == draftCalls ? null : new CostEstimateDto(draftCalls, external, Share(measured.Input, draftCalls, finalCalls), Share(measured.Output, draftCalls, finalCalls), at),
            };
        }

        var limits = steps.Where(step => step.MaxOutputTokens is not null).ToList();
        int? Limit(bool draft) => limits.Count == 0
            ? null
            : (int)Math.Min(int.MaxValue, limits.Sum(step => step.MaxOutputTokens!.Value * (draft ? 1 : rounds.GetValueOrDefault(step.Id, 1))));
        return new CostEstimateDto(finalCalls, finalExternal, null, Limit(draft: false), null)
        {
            Draft = finalCalls == draftCalls ? null : new CostEstimateDto(draftCalls, external, null, Limit(draft: true), null),
        };
    }

    // The lead of each helper (R7.10): the owner of a frame that calls the widgets inside it.
    private static Dictionary<string, string> Leads(WorkflowDocument workflow, IWidgetCatalog catalog)
    {
        var leads = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var frame in (workflow.Frames ?? []).Where(frame => IsLead(frame.Owner)))
        {
            foreach (var member in frame.Widgets)
            {
                leads[member] = frame.Owner;
            }
        }

        return leads;

        bool IsLead(string id) =>
            workflow.Widgets.FirstOrDefault(node => node.Id == id) is { } owner
            && catalog.TryGetDescriptor(owner.Type, out var descriptor) && descriptor.Frame is { CallsHelpers: true };
    }

    // The step's own token budget, when its widget has one.
    private static int? Budget(WidgetNode node, Core.Descriptors.WidgetDescriptor descriptor) =>
        descriptor.Properties.FirstOrDefault(property => property.Id == MaxTokensProperty) is { } most
            ? Math.Clamp(Number(node.Properties?[MaxTokensProperty]) ?? Number(most.Default) ?? int.MaxValue, 0, (int)(most.Max ?? int.MaxValue))
            : null;

    // The most requests one run of the step makes: a widget that lets its model call tools (R7.5) or helpers (R7.10) asks
    // once per step of its budget, and once more for the last answer; any other widget asks once.
    private static int Calls(WidgetNode node, Core.Descriptors.WidgetDescriptor descriptor) =>
        (descriptor.MayAsk(node.Properties) || descriptor.Frame is { CallsHelpers: true }) && descriptor.Properties.FirstOrDefault(property => property.Id == MaxStepsProperty) is { } property
            ? Math.Clamp(Number(node.Properties?[MaxStepsProperty]) ?? Number(property.Default) ?? 1, 1, (int)(property.Max ?? 50)) + 1
            : 1;

    /// <summary>
    /// The most rounds each widget runs in a final run: the members of a frame whose owner has a <c>maxRounds</c>
    /// property (Repeat Until, R3.2), and the owner itself, which may judge each round. Other widgets are absent (one run).
    /// </summary>
    /// <param name="workflow">The workflow.</param>
    /// <param name="catalog">The widget catalog, for the default when the owner doesn't set its rounds.</param>
    /// <returns>The rounds by widget id.</returns>
    internal static Dictionary<string, int> Rounds(WorkflowDocument workflow, IWidgetCatalog catalog)
    {
        var rounds = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var frame in workflow.Frames ?? [])
        {
            var owner = workflow.Widgets.FirstOrDefault(node => node.Id == frame.Owner);
            if (owner is null || !catalog.TryGetDescriptor(owner.Type, out var descriptor)
                || descriptor.Properties.FirstOrDefault(property => property.Id == MaxRoundsProperty) is not { } property)
            {
                continue;
            }

            var count = Math.Clamp(Number(owner.Properties?[MaxRoundsProperty]) ?? Number(property.Default) ?? 1, 1, 10);
            rounds[owner.Id] = count;
            foreach (var member in frame.Widgets)
            {
                rounds[member] = count;
            }
        }

        return rounds;
    }

    private static int Share(int tokens, int draftCalls, int finalCalls) => (int)Math.Ceiling((double)tokens * draftCalls / finalCalls);

    /// <summary>
    /// The tokens the model steps read and wrote in a stored run: what the server counted when it did, which alone knows
    /// how often a step asked its model; else inputs by their full size, and outputs by the size the next step received
    /// (previews are shortened) or by the preview.
    /// </summary>
    /// <param name="events">The stored run's events.</param>
    /// <param name="modelSteps">The model steps on the canvas.</param>
    /// <returns>The tokens, or <see langword="null"/> when none of the model steps ran in it.</returns>
    internal static (int Input, int Output)? FromRun(string events, IReadOnlySet<string> modelSteps)
    {
        var succeeded = RunHistory.ReadEvents(events).OfType<WidgetSucceeded>().ToList();
        var ran = succeeded.Where(step => modelSteps.Contains(step.WidgetId)).ToList();
        if (ran.Count == 0)
        {
            return null;
        }

        var input = ran.Sum(step => step.Usage?.InputTokens is > 0 and var counted ? counted : Tokens(step.Inputs.Sum(value => (long)value.Size)));
        var output = ran.Sum(step => step.Usage?.OutputTokens is > 0 and var counted ? counted : Tokens(succeeded.SelectMany(next => next.Inputs).Where(value => value.FromWidgetId == step.WidgetId).Select(value => value.Size).DefaultIfEmpty(0).Max()
            is > 0 and var received ? received : step.Outputs.Sum(value => (long)value.Text.Length)));
        return ((int)Math.Min(int.MaxValue, input), (int)Math.Min(int.MaxValue, output));
    }

    private static int Tokens(long characters) => (int)Math.Min(int.MaxValue, (characters + CharactersPerToken - 1) / CharactersPerToken);

    private static string? Text(JsonNode? node) => node?.GetValueKind() == JsonValueKind.String ? node.GetValue<string>().Trim() : null;

    private static int? Number(JsonNode? node) => node is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;
}
