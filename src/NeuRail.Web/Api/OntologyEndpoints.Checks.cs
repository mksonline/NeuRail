using System.Text;
using System.Text.Json;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Descriptions;
using NeuRail.Infrastructure.Ontologies;
using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using SourceNames = NeuRail.Web.Client.Ontologies.SourceNames;

namespace NeuRail.Web.Api;

/// <content>The ontology endpoints' checks: the editor's check, refreshing suggestions, the server-side validation context and input checks, and the workflows that use an ontology.</content>
internal static partial class OntologyEndpoints
{
    private static async Task<Results<NotFound, ValidationProblem, Ok<OntologyCheckResultDto>>> CheckAsync(
        OntologyCheckDto input, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(input.Format))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["format"] = ["Choose yaml or json."] }, title: ProblemTitle);
        }

        OntologyDocument? suggested = null;
        if (input.Id is { } id)
        {
            var row = await db.Ontologies.AsNoTracking().Where(each => each.Id == id).Select(each => new { each.Suggested }).FirstOrDefaultAsync(cancellationToken);
            if (row is null)
            {
                return TypedResults.NotFound();
            }

            suggested = row.Suggested is null ? null : OntologySerializer.Read(row.Suggested, OntologyFormat.Yaml).Document;
        }

        var text = input.Document ?? string.Empty;
        var read = OntologySerializer.Read(text, input.Format);
        var context = await ContextAsync(db, read.Document, suggested, cancellationToken);
        var result = OntologyValidator.Default.Check(text, input.Format, context);
        var issues = result.Issues.Concat(await PersonalWarningsAsync(db, read.Document, cancellationToken));
        return TypedResults.Ok(new OntologyCheckResultDto([.. issues.Select(issue => new OntologyIssueDto(issue, result.Positions.Find(issue.Path)))]));
    }

    // Only the server knows which values looked personal (R7.14).
    private static async Task<IEnumerable<ValidationIssue>> PersonalWarningsAsync(NeuRailDbContext db, OntologyDocument? document, CancellationToken cancellationToken) =>
        document is null ? [] : OntologyLabels.Warnings(document, await PersonalColumns.FindAsync(db, document, cancellationToken));

    private static async Task<Results<NotFound, ValidationProblem, Ok<OntologyDto>>> RefreshAsync(
        Guid id, OntologyRefreshDto input, HttpContext context, NeuRailDbContext db, OntologySuggestions suggestions, OntologyHelpers helpers, AuditLog audit,
        TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var row = await db.Ontologies.FirstOrDefaultAsync(each => each.Id == id, cancellationToken);
        if (row is null)
        {
            return TypedResults.NotFound();
        }

        var sources = input.Sources ?? [];
        if (sources.Count is 0 or > OntologySuggestions.MaxSources
            || sources.Any(source => string.IsNullOrWhiteSpace(source.Name) || source.Name.Length > 200 || source.Path?.Length > 1024))
        {
            return Problem("sources", $"Choose 1 to {OntologySuggestions.MaxSources} sources: a database credential, a CSV or Excel file in a store, or a store's documents.");
        }

        if (input.Assistant?.Length > 200)
        {
            return Problem("assistant", "Choose an assistant from the list.");
        }

        var baseline = row.Suggested is null ? null : OntologySerializer.Read(row.Suggested, OntologyFormat.Yaml).Document;
        OntologyDocument draft;
        try
        {
            // A model helps only with documents, and only when one was chosen.
            var helper = string.IsNullOrWhiteSpace(input.Assistant) || sources.All(source => KindOf(source) != OntologySourceKind.Documents)
                ? null
                : await helpers.ResolveAsync(input.Assistant.Trim(), cancellationToken);
            draft = await suggestions.RefreshAsync(
                row.Name,
                baseline,
                [.. sources.Select(source => new OntologySource(KindOf(source), source.Name.Trim(), source.Path?.Trim()))],
                cancellationToken,
                helper);
        }
        catch (WidgetException exception)
        {
            return Problem("sources", $"{exception.Message} {exception.Recommendation}".Trim());
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        row.Suggested = OntologySerializer.Write(draft, OntologyFormat.Yaml);
        row.SuggestedAt = now;

        // A new, empty ontology starts from the suggestion: every thing a draft card until the user confirms it.
        if (OntologySerializer.Read(row.Document, row.Format).Document is not { Classes.Count: > 0 })
        {
            // What was Confidential before it was emptied still is.
            var removed = RemovedLabel.Read(row.RemovedLabels);
            var named = SourceNames.Given(draft, await LayersAsync(db, cancellationToken, draft), null);
            var filled = OntologyLabels.PutBack(named with { Name = row.Name }, removed);
            row.Document = OntologySerializer.Write(filled, row.Format);
            row.RemovedLabels = RemovedLabel.Write(OntologyLabels.Removed(removed, null, filled));
            row.Version++;
            row.UpdatedAt = now;
            row.UpdatedBy = ApiEndpoints.UserName(context);
        }

        var actor = ApiEndpoints.Actor(context);
        await audit.WriteAsync(new AuditEntry(AuditEventTypes.OntologySuggestionsRefreshed, actor.UserId, db.CurrentWorkspaceId, row.Name), cancellationToken);
        return TypedResults.Ok(await ToDtoAsync(db, row, cancellationToken));
    }

    // A store's CSV or Excel file is a table; anything else in a store is documents; a credential is a database.
    private static OntologySourceKind KindOf(OntologySourceDto source) =>
        !ReferenceSyntax.Store.HasReferences(source.Name) ? OntologySourceKind.Database
        : TableFiles.CanRead(source.Path) ? OntologySourceKind.File
        : OntologySourceKind.Documents;

    /// <summary>The workflows that refer to an ontology, as "Project · Workflow", in name order.</summary>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="name">The ontology's name.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>The workflows.</returns>
    internal static async Task<IReadOnlyList<string>> WorkflowsUsingAsync(NeuRailDbContext db, string name, CancellationToken cancellationToken)
    {
        var workflows = (await db.Workflows.AsNoTracking().Select(workflow => new { workflow.ProjectId, workflow.WorkflowId, workflow.Document }).ToListAsync(cancellationToken))
            .Where(workflow => ReferenceUsage.RefersTo(workflow.Document, ReferenceSyntax.Ontology, name))
            .ToList();
        if (workflows.Count == 0)
        {
            return [];
        }

        var projectIds = workflows.Select(workflow => workflow.ProjectId).ToHashSet();
        var projects = await db.Projects.AsNoTracking().Where(project => projectIds.Contains(project.Id)).ToDictionaryAsync(project => project.Id, project => project.Name, cancellationToken);
        return [.. workflows
            .Select(workflow => $"{projects.GetValueOrDefault(workflow.ProjectId, "?")} · {WorkflowName(workflow.Document) ?? workflow.WorkflowId}")
            .Order(StringComparer.OrdinalIgnoreCase)];
    }

    private static string? WorkflowName(string document)
    {
        try
        {
            using var json = JsonDocument.Parse(document);
            return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
                ? name.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // What the server knows and the browser doesn't: the workspace's sources and the ontologies a document imports.
    private static async Task<OntologyValidationContext> ContextAsync(NeuRailDbContext db, OntologyDocument? document, OntologyDocument? suggested, CancellationToken cancellationToken)
    {
        var credentials = await db.Credentials.AsNoTracking().Where(row => row.Kind == DatabaseCredentialKind.KindId).Select(row => row.Name).ToListAsync(cancellationToken);
        var stores = await db.DocumentStores.AsNoTracking().Select(row => row.Name).ToListAsync(cancellationToken);
        var sources = new HashSet<string>(credentials.Concat(stores.Select(ReferenceSyntax.Store.Reference)), StringComparer.OrdinalIgnoreCase);

        // The imports, followed to the depth the validator allows.
        var imported = new Dictionary<string, OntologyDocument>(StringComparer.OrdinalIgnoreCase);
        var wanted = document?.Imports.Where(name => ReferenceNames.IsValid(name)).ToList() ?? [];
        for (var depth = 0; depth < OntologyLimits.MaxImportDepth && wanted.Count > 0; depth++)
        {
            var rows = await db.Ontologies.AsNoTracking().Where(row => wanted.Contains(row.Name)).Select(row => new { row.Name, row.Document, row.Format }).ToListAsync(cancellationToken);
            wanted = [];
            foreach (var row in rows.Where(row => !imported.ContainsKey(row.Name)))
            {
                if (OntologySerializer.Read(row.Document, row.Format).Document is { } found)
                {
                    imported[row.Name] = found;
                    wanted.AddRange(found.Imports.Where(name => ReferenceNames.IsValid(name) && !imported.ContainsKey(name)));
                }
            }
        }

        return new OntologyValidationContext
        {
            Sources = sources,
            Suggested = suggested,
            ResolveImport = name => imported.GetValueOrDefault(name),
        };
    }

    private static async Task<ValidationProblem?> ValidateAsync(OntologyInputDto input, Guid? id, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (!ReferenceNames.IsValid(input.Name ?? string.Empty))
        {
            errors["name"] = [ReferenceNames.Rule];
        }
        else if (await db.Ontologies.AnyAsync(row => row.Name == input.Name && row.Id != id, cancellationToken))
        {
            // The column compares without case, so this finds Sales for sales too.
            errors["name"] = [NameInUse(input.Name!)];
        }

        if (id is null)
        {
            await ApiEndpoints.CheckCapAsync(db.Ontologies, MaxPerWorkspace, "ontologies", errors, cancellationToken);
        }

        if (input.Description?.Length > OntologyRecord.MaxDescriptionLength)
        {
            errors["description"] = [$"Keep the description to {OntologyRecord.MaxDescriptionLength} characters."];
        }

        if (input.Reason?.Length > 200 || input.Reset?.Length > 200)
        {
            errors[input.Reason?.Length > 200 ? "reason" : "reset"] = ["Keep it to 200 characters."];
        }

        if (!Enum.IsDefined(input.Format))
        {
            errors["format"] = ["Choose yaml or json."];
        }
        else if (input.Document is null || Encoding.UTF8.GetByteCount(input.Document) > OntologyLimits.MaxBytes)
        {
            errors["document"] = [$"Keep the document to {OntologyLimits.MaxBytes / 1024} KB."];
        }
        else if (!string.IsNullOrWhiteSpace(input.Document))
        {
            // The document must read and keep to the caps, and nothing that looks like a secret is ever stored.
            var read = OntologySerializer.Read(input.Document, input.Format);
            var issues = read.Document is null ? read.Issues : read.Issues.Concat(OntologyValidator.Default.Validate(read.Document, OntologyValidationContext.Empty));
            var refused = issues.Where(issue => issue.Severity == IssueSeverity.Error
                && (read.Document is null || issue.Code is IssueCodes.OntologySecret or IssueCodes.OntologyTooLarge)).ToList();
            if (refused.Count > 0)
            {
                errors["document"] = [.. refused.Take(20).Select(Describe)];
            }
        }

        return errors.Count == 0 ? null : TypedResults.ValidationProblem(errors, title: ProblemTitle);
    }
}
