using System.Text;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Core.Validation;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <content>The ontology endpoints that move documents in and out: import, export and the check report (SARIF or JSON).</content>
internal static partial class OntologyEndpoints
{
    // The saved ontology's check as SARIF 2.1.0 or JSON (spec §5.5b): names, messages and positions, never data values.
    private static async Task<Results<NotFound, ValidationProblem, FileContentHttpResult>> CheckReportAsync(
        Guid id, string? format, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        var sarif = string.IsNullOrEmpty(format) || string.Equals(format, "sarif", StringComparison.OrdinalIgnoreCase);
        if (!sarif && !string.Equals(format, "json", StringComparison.OrdinalIgnoreCase))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["format"] = ["Export the check as sarif or json."] }, title: ProblemTitle);
        }

        var row = await db.Ontologies.AsNoTracking().FirstOrDefaultAsync(each => each.Id == id, cancellationToken);
        if (row is null)
        {
            return TypedResults.NotFound();
        }

        var suggested = row.Suggested is null ? null : OntologySerializer.Read(row.Suggested, OntologyFormat.Yaml).Document;
        var document = OntologySerializer.Read(row.Document, row.Format).Document;
        var context = await ContextAsync(db, document, suggested, cancellationToken);
        var result = OntologyValidator.Default.Check(row.Document, row.Format, context);
        var file = FileName(row.Name) + (row.Format == OntologyFormat.Json ? ".ontology.json" : ".ontology.yaml");
        List<(ValidationIssue Issue, OntologySpan? Span)> issues = [.. result.Issues.Concat(await PersonalWarningsAsync(db, document, cancellationToken)).Select(issue => (issue, result.Positions.Find(issue.Path)))];
        return sarif
            ? TypedResults.File(Encoding.UTF8.GetBytes(OntologyCheckReport.Sarif(file, issues)), "application/sarif+json", FileName(row.Name) + ".check.sarif")
            : TypedResults.File(Encoding.UTF8.GetBytes(OntologyCheckReport.Json(file, issues)), "application/json", FileName(row.Name) + ".check.json");
    }

    private static async Task<Results<NotFound, ValidationProblem, FileContentHttpResult>> ExportAsync(
        Guid id, string? format, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        var row = await db.Ontologies.AsNoTracking().FirstOrDefaultAsync(each => each.Id == id, cancellationToken);
        if (row is null)
        {
            return TypedResults.NotFound();
        }

        OntologyFormat target;
        if (string.IsNullOrEmpty(format))
        {
            target = row.Format;
        }
        else if (!Enum.TryParse(format, ignoreCase: true, out target) || !Enum.IsDefined(target))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["format"] = ["Export as yaml or json."] }, title: ProblemTitle);
        }

        // The same format exports the text as saved; the other is written from the document, which keeps every value.
        var text = target == row.Format ? row.Document : OntologySerializer.Read(row.Document, row.Format).Document is { } document ? OntologySerializer.Write(document, target) : null;
        if (text is null)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["format"] = ["The ontology doesn't read, so it can only be exported as it was saved."] }, title: ProblemTitle);
        }

        var extension = target == OntologyFormat.Json ? ".ontology.json" : ".ontology.yaml";
        var type = target == OntologyFormat.Json ? "application/json" : "application/yaml";
        return TypedResults.File(Encoding.UTF8.GetBytes(text), type, FileName(row.Name) + extension);
    }

    private static async Task<Results<ValidationProblem, Created<OntologyDto>>> ImportAsync(
        OntologyImportDto input, HttpContext context, NeuRailDbContext db, AuditLog audit, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var extension = Path.GetExtension(input.FileName ?? string.Empty).ToLowerInvariant();
        OntologyFormat? format = extension switch
        {
            ".yaml" or ".yml" => OntologyFormat.Yaml,
            ".json" => OntologyFormat.Json,
            _ => null,
        };
        if (format is null)
        {
            errors["fileName"] = ["Import a .yaml, .yml or .json file."];
        }

        if (input.Content is null || Encoding.UTF8.GetByteCount(input.Content) > OntologyLimits.MaxBytes)
        {
            errors["content"] = [$"Import a file of at most {OntologyLimits.MaxBytes / 1024} KB."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors, title: ProblemTitle);
        }

        var read = OntologySerializer.Read(input.Content!, format!.Value);
        if (read.Document is null)
        {
            return DocumentProblem("content", read.Issues);
        }

        var stem = Path.GetFileNameWithoutExtension(input.FileName!);
        stem = stem.EndsWith(".ontology", StringComparison.OrdinalIgnoreCase) ? stem[..^".ontology".Length] : stem;
        var name = ApiEndpoints.Optional(input.Name) ?? (ReferenceNames.IsValid(read.Document.Name ?? string.Empty) ? read.Document.Name! : stem);
        var text = OntologySerializer.Write(read.Document, format.Value);
        var create = new OntologyInputDto(name, read.Document.Description is { Length: <= OntologyRecord.MaxDescriptionLength } description ? description : null, format.Value, text, Reason: input.Reason);
        if (await ValidateAsync(create, null, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        return await AddAsync(create, AuditEventTypes.OntologyImported, context, db, audit, timeProvider, cancellationToken);
    }

    private static string FileName(string name)
    {
        var slug = new StringBuilder();
        foreach (var c in name.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                slug.Append(c);
            }
            else if (slug.Length > 0 && slug[^1] != '-')
            {
                slug.Append('-');
            }
        }

        return slug.Length == 0 ? "ontology" : slug.ToString().TrimEnd('-');
    }
}
