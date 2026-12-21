using System.Globalization;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Ontology;
using NeuRail.Core.Serialization;
using NeuRail.Core.Validation;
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
/// <param name="dialects">QueryGuard's dialects, one per database engine.</param>
internal sealed class RunChecks(
    NeuRailDbContext db,
    IWidgetCatalog catalog,
    CredentialService credentials,
    ToolRunGate gate,
    IOptions<ToolOptions> toolOptions,
    EnvironmentDetector environment,
    IRequirementChecker requirements,
    NeuRailLimits limits,
    IEnumerable<IQueryDialect> dialects)
{
    /// <summary>The checks that stop a run before it starts; every issue is an error.</summary>
    /// <param name="workflow">The workflow to run.</param>
    /// <param name="projectId">The project that runs it.</param>
    /// <param name="configuration">The project's Configuration.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>The issues; none means the run may start.</returns>
    public async Task<List<ValidationIssue>> BeforeRunAsync(
        WorkflowDocument workflow, Guid projectId, ProjectConfiguration? configuration, CancellationToken cancellationToken)
    {
        var issues = await WorkflowReferences.CheckAsync(workflow, catalog, db, IssueSeverity.Error, string.Empty, cancellationToken, configuration);
        issues.AddRange((await RunGuards.QueriesAsync(workflow, catalog, db, dialects, cancellationToken)).Where(issue => issue.Severity == IssueSeverity.Error));
        issues.AddRange(await RunGuards.ToolsAsync(workflow, catalog, db, projectId, toolOptions.Value, gate, cancellationToken));
        issues.AddRange(await RunGuards.ConfidentialAsync(workflow, catalog, db, credentials, configuration, environment, IssueSeverity.Error, cancellationToken));
        return issues;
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
                    "Split it into smaller workflows, or ask whoever runs this NeuRail server to raise Flowchemy:Limits:MaxWidgetsPerRun.")
                .AtPath("widgets"));
        }

        issues.AddRange(new WorkflowValidator(catalog).Validate(workflow)
            .Select(issue => issue.Code == IssueCodes.RequiredInputNotLinked ? issue with { Severity = IssueSeverity.Error } : issue));
        issues.AddRange((await BeforeRunAsync(workflow, projectId, configuration, cancellationToken))
            .Select(issue => issue.Code == IssueCodes.ToolNotConfirmed ? issue with { Severity = IssueSeverity.Warning } : issue));

        // A key typed into a property (DEC-109): a warning here, and what refuses an export.
        issues.AddRange(SecretProperties.Find(workflow, IssueSeverity.Warning));

        // QueryGuard's warnings (FCH75xx) never stop a run, so only Check lists them.
        issues.AddRange((await RunGuards.QueriesAsync(workflow, catalog, db, dialects, cancellationToken)).Where(issue => issue.Severity != IssueSeverity.Error));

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

        ProjectReadOptions.Default.CapIssues(issues);
        return issues;
    }

    /// <summary>The widget an issue's path points into, such as <c>widgets[2].properties.model</c>.</summary>
    /// <param name="workflow">The workflow the path is in.</param>
    /// <param name="path">The issue's path.</param>
    /// <returns>The widget's id, or <see langword="null"/> when the path isn't inside a widget.</returns>
    public static string? WidgetOf(WorkflowDocument workflow, string? path)
    {
        const string Prefix = "widgets[";
        if (path is null || !path.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var end = path.IndexOf(']', StringComparison.Ordinal);
        return end > Prefix.Length
            && int.TryParse(path.AsSpan(Prefix.Length, end - Prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var index)
            && index < workflow.Widgets.Count
                ? workflow.Widgets[index].Id
                : null;
    }
}
