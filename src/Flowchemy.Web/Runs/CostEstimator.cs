using System.Text.Json;
using System.Text.Json.Nodes;
using Flowchemy.Core.Catalog;
using Flowchemy.Core.Model;
using Flowchemy.Core.Runs;
using Flowchemy.Core.Widgets;
using Flowchemy.Infrastructure.Credentials;
using Flowchemy.Infrastructure.Data;
using Flowchemy.Web.Client.Api;
using Microsoft.EntityFrameworkCore;

namespace Flowchemy.Web.Runs;

/// <summary>
/// Check's cost estimate (R1.58): how many steps call a model, how many of them go to a provider that isn't local,
/// and about how many tokens they read and write. Tokens come from the workflow's last whole, successful run when there
/// is one, else from the output limits the design sets. There are no prices: they change, and local models cost
/// nothing (owner, 2026-12-13).
/// </summary>
/// <param name="db">The workspace-scoped database.</param>
/// <param name="catalog">The widget catalog.</param>
/// <param name="credentials">The credential service, which knows which credentials are local.</param>
internal sealed class CostEstimator(FlowchemyDbContext db, IWidgetCatalog catalog, CredentialService credentials)
{
    /// <summary>Characters per token, a common rule of thumb for English text.</summary>
    public const int CharactersPerToken = 4;

    private const string MaxOutputTokensProperty = "maxOutputTokens";

    /// <summary>Estimates a run of the workflow.</summary>
    /// <param name="projectId">The project.</param>
    /// <param name="workflow">The workflow as it is on the canvas.</param>
    /// <param name="configuration">The project's Configuration, for its default assistant.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>The estimate.</returns>
    public async Task<CostEstimateDto> EstimateAsync(Guid projectId, WorkflowDocument workflow, ProjectConfiguration? configuration, CancellationToken cancellationToken)
    {
        // A model step is one with a credential or assistant field; which one it uses decides where it goes.
        var steps = new List<(string Id, string? Credential, int? MaxOutputTokens)>();
        var assistants = await db.Assistants.AsNoTracking()
            .Select(assistant => new { assistant.Name, assistant.CredentialName, assistant.MaxOutputTokens })
            .ToListAsync(cancellationToken);
        foreach (var node in workflow.Widgets)
        {
            if (!catalog.TryGetDescriptor(node.Type, out var descriptor)
                || !descriptor.Properties.Any(property => property.Editor is Editors.Credential or Editors.Assistant))
            {
                continue;
            }

            var credential = descriptor.Properties.Where(property => property.Editor == Editors.Credential).Select(property => Text(node.Properties?[property.Id])).FirstOrDefault(text => text is { Length: > 0 });
            var assistantName = descriptor.Properties.Where(property => property.Editor == Editors.Assistant).Select(property => Text(node.Properties?[property.Id])).FirstOrDefault(text => text is { Length: > 0 })
                ?? (credential is null ? configuration?.DefaultAssistant : null);
            var assistant = assistantName is null ? null : assistants.FirstOrDefault(row => string.Equals(row.Name, assistantName, StringComparison.OrdinalIgnoreCase));
            steps.Add(assistant is not null
                ? (node.Id, assistant.CredentialName, assistant.MaxOutputTokens)
                : (node.Id, credential, Number(node.Properties?[MaxOutputTokensProperty])));
        }

        var summaries = await credentials.ListAsync(cancellationToken);
        var external = steps.Count(step => step.Credential is { } name
            && summaries.FirstOrDefault(summary => string.Equals(summary.Name, name, StringComparison.OrdinalIgnoreCase)) is not { IsLocal: true });
        if (steps.Count == 0)
        {
            return new CostEstimateDto(0, 0, 0, 0, null);
        }

        var last = await db.Runs.AsNoTracking()
            .Where(run => run.ProjectId == projectId && run.WorkflowId == workflow.Id && run.TargetWidgetId == null && run.Status == RunRecordStatus.Succeeded)
            .OrderByDescending(run => run.StartedAt)
            .Select(run => new { run.StartedAt, run.Events })
            .FirstOrDefaultAsync(cancellationToken);
        if (last is not null && FromRun(last.Events, steps.Select(step => step.Id).ToHashSet(StringComparer.Ordinal)) is { } measured)
        {
            return new CostEstimateDto(steps.Count, external, measured.Input, measured.Output, DateTime.SpecifyKind(last.StartedAt, DateTimeKind.Utc));
        }

        var limits = steps.Select(step => step.MaxOutputTokens).OfType<int>().ToList();
        return new CostEstimateDto(steps.Count, external, null, limits.Count == 0 ? null : limits.Sum(), null);
    }

    /// <summary>
    /// The tokens the model steps read and wrote in a stored run: inputs by their full size, outputs by the size the
    /// next step received (previews are shortened), else by the preview.
    /// </summary>
    /// <param name="events">The stored run's events.</param>
    /// <param name="modelSteps">The model steps on the canvas.</param>
    /// <returns>The tokens, or <see langword="null"/> when none of the model steps ran in it.</returns>
    internal static (int Input, int Output)? FromRun(string events, IReadOnlySet<string> modelSteps)
    {
        List<RunEvent>? stored;
        try
        {
            stored = JsonSerializer.Deserialize<List<RunEvent>>(events, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return null;
        }

        var succeeded = stored?.OfType<WidgetSucceeded>().ToList() ?? [];
        var ran = succeeded.Where(step => modelSteps.Contains(step.WidgetId)).ToList();
        if (ran.Count == 0)
        {
            return null;
        }

        long input = ran.Sum(step => (long)step.Inputs.Sum(value => value.Size));
        long output = ran.Sum(step => (long)(succeeded.SelectMany(next => next.Inputs).Where(value => value.FromWidgetId == step.WidgetId).Select(value => value.Size).DefaultIfEmpty(0).Max()
            is > 0 and var received ? received : step.Outputs.Sum(value => value.Text.Length)));
        return (Tokens(input), Tokens(output));
    }

    private static int Tokens(long characters) => (int)Math.Min(int.MaxValue, (characters + CharactersPerToken - 1) / CharactersPerToken);

    private static string? Text(JsonNode? node) => node?.GetValueKind() == JsonValueKind.String ? node.GetValue<string>().Trim() : null;

    private static int? Number(JsonNode? node) => node is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;
}
