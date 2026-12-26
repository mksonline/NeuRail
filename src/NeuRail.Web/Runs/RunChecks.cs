using System.Globalization;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Engine;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Readiness;
using NeuRail.Infrastructure.Tools;
using NeuRail.Web.Api;
using NeuRail.Web.Hosting;
using Microsoft.Extensions.Options;

namespace NeuRail.Web.Runs;

/// <summary>
/// The checks a workflow passes before it runs, shared by Run and Check (R1.24, R1.58): references, tools and
/// Confidential content (FCH5001–FCH5013). Check adds the engine's graph checks and the widgets' requirements, so it
/// lists before a run what the run would refuse or fail on.
/// </summary>
/// <param name="db">The workspace-scoped database.</param>
/// <param name="catalog">The widget catalog.</param>
/// <param name="credentials">The credential service, which knows which credentials are local.</param>
/// <param name="gate">The request's tool gate, which receives the confirmed tools.</param>
/// <param name="toolOptions">The tool settings.</param>
/// <param name="environment">The server's components.</param>
/// <param name="requirements">Checks a widget's <c>[Requires]</c> entries.</param>
/// <param name="limits">The configured limits.</param>
/// <param name="databases">The database credential kind, which knows each engine's query dialect and store.</param>
/// <param name="connections">The workspace's assistants: their providers, and whether they are local.</param>
internal sealed class RunChecks(
    NeuRailDbContext db,
    IWidgetCatalog catalog,
    CredentialService credentials,
    ToolRunGate gate,
    IOptions<ToolOptions> toolOptions,
    EnvironmentDetector environment,
    IRequirementChecker requirements,
    NeuRailLimits limits,
    DatabaseCredentialKind databases,
    ModelConnections connections)
{
    /// <summary>The text of each widget with placeholders, as the widget after it gets it, before any input fills it (R9.6).</summary>
    /// <param name="workflow">The workflow.</param>
    /// <returns>The texts by widget id, each cut to <see cref="Client.Api.CheckResultDto.MaxPreviewLength"/>.</returns>
    public Dictionary<string, string> Previews(WorkflowDocument workflow)
    {
        var previews = new Dictionary<string, string>(StringComparer.Ordinal);
        var texts = workflow.Widgets.Where(node => catalog.TryGetDescriptor(node.Type, out _))
            .Select(node => (Node: node, Widget: catalog.Create(node.Type)))
            .Where(each => each.Widget is IPlaceholderWidget);
        foreach (var (node, widget) in texts)
        {
            WidgetPropertyBinder.Bind(widget, node.Properties);
            var preview = ((IPlaceholderWidget)widget).Preview();
            const int Most = Client.Api.CheckResultDto.MaxPreviewLength;
            // A pair of surrogates isn't cut in two.
            var end = Most - (preview.Length > Most && char.IsHighSurrogate(preview[Most - 2]) ? 2 : 1);
            previews[node.Id] = preview.Length <= Most ? preview : string.Concat(preview.AsSpan(0, end), "…");
        }

        return previews;
    }

    /// <summary>The checks that stop a run before it starts; every issue is an error.</summary>
    /// <param name="workflow">The workflow to run.</param>
    /// <param name="projectId">The project that runs it.</param>
    /// <param name="configuration">The project's Configuration.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>The issues; none means the run may start.</returns>
    public async Task<List<ValidationIssue>> BeforeRunAsync(
        WorkflowDocument workflow, Guid projectId, ProjectConfiguration? configuration, CancellationToken cancellationToken)
    {
        var issues = await WorkflowReferences.CheckAsync(workflow, catalog, db, databases, IssueSeverity.Error, string.Empty, cancellationToken, configuration);
        issues.AddRange(workflow.Widgets.SelectMany((node, i) => catalog.TryGetDescriptor(node.Type, out var descriptor)
            ? descriptor.Properties.Select(property => ReferenceRules.Misplaced(property, node.Properties?[property.Id])).OfType<ValidationIssue>()
                .Select(issue => issue.AtPath($"widgets[{i}].properties.{issue.Path}"))
            : []));
        issues.AddRange((await RunGuards.QueriesAsync(workflow, catalog, db, databases, cancellationToken)).Where(issue => issue.Severity == IssueSeverity.Error));
        issues.AddRange(await RunGuards.ToolsAsync(workflow, catalog, db, projectId, toolOptions.Value, gate, cancellationToken, configuration?.Agents));
        issues.AddRange(await RunGuards.ConfidentialAsync(workflow, catalog, db, credentials, connections, databases, configuration, environment, IssueSeverity.Error, cancellationToken));
        return [.. issues.Select(issue => issue.In(workflow))];
    }

    /// <summary>
    /// Check: the engine's graph checks as on a run (an unlinked required input is an error), the checks before a run,
    /// and each missing required component. A tool the project hasn't confirmed and a missing component are warnings:
    /// the run asks for the confirmation, and a missing component fails only its own step.
    /// </summary>
    /// <param name="workflow">The workflow to check.</param>
    /// <param name="projectId">The project it belongs to.</param>
    /// <param name="configuration">The project's Configuration.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>The issues, in the order a run would meet them, at most <see cref="ProjectReadOptions.MaxIssues"/> of them.</returns>
    public async Task<List<ValidationIssue>> CheckAsync(
        WorkflowDocument workflow, Guid projectId, ProjectConfiguration? configuration, CancellationToken cancellationToken)
    {
        var issues = new List<ValidationIssue>();
        if (workflow.Widgets.Count > limits.MaxWidgetsPerRun)
        {
            issues.Add(ValidationIssue.Error(
                    IssueCodes.TooManyWidgets,
                    $"The workflow has {workflow.Widgets.Count} widgets, but a run can have at most {limits.MaxWidgetsPerRun}.",
                    "Split it into smaller workflows, or ask an administrator to raise the limit on a run's widgets.")
                .AtPath("widgets"));
        }

        issues.AddRange(new WorkflowValidator(catalog).Validate(workflow)
            .Select(issue => issue.Code == IssueCodes.RequiredInputNotLinked ? issue with { Severity = IssueSeverity.Error } : issue));
        issues.AddRange((await BeforeRunAsync(workflow, projectId, configuration, cancellationToken))
            .Select(issue => issue.Code == IssueCodes.ToolNotConfirmed ? issue with { Severity = IssueSeverity.Warning } : issue));

        // A key typed into a property (DEC-109): a warning here, and what refuses an export.
        issues.AddRange(SecretProperties.Find(workflow, IssueSeverity.Warning));

        // QueryGuard's warnings (FCH75xx) never stop a run, so only Check lists them.
        issues.AddRange((await RunGuards.QueriesAsync(workflow, catalog, db, databases, cancellationToken)).Where(issue => issue.Severity != IssueSeverity.Error));

        issues.AddRange(await RunGuards.UnusedSettingsAsync(workflow, catalog, connections, cancellationToken, configuration?.Agents));

        for (var i = 0; i < workflow.Widgets.Count; i++)
        {
            var node = workflow.Widgets[i];
            if (!catalog.TryGetDescriptor(node.Type, out var descriptor))
            {
                continue;
            }

            foreach (var requirement in descriptor.Requirements.Where(requirement => !requirement.Optional))
            {
                if (await requirements.CheckAsync(requirement, cancellationToken) is { } problem)
                {
                    var label = string.IsNullOrWhiteSpace(node.Label) ? descriptor.Name : node.Label;
                    issues.Add(ValidationIssue.Warning(IssueCodes.RequirementMissing, $"{label}: {problem.Message}", problem.Recommendation)
                        .AtPath(string.Create(CultureInfo.InvariantCulture, $"widgets[{i}]")));
                }
            }
        }

        issues = [.. issues.Select(issue => issue.In(workflow))];
        ProjectReadOptions.Default.CapIssues(issues);
        return issues;
    }
}
