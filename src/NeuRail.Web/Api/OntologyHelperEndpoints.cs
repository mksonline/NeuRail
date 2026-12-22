using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Ontologies;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>
/// The Data Map's helpers on <c>/api/v1/ontologies/{id}</c> (spec §5.3a, §5.5 layer 4): a sample check of the links
/// and rules, Peek at a thing's rows with Confidential details masked, and edit by typing through a helper model. Each
/// reads only the caller's workspace (the ontology must be theirs), is rate-limited and size-limited.
/// </summary>
internal static class OntologyHelperEndpoints
{
    private const string ProblemTitle = "The request has problems.";

    /// <summary>Maps the helper endpoints on the ontology group.</summary>
    /// <param name="ontologies">The <c>/ontologies</c> group.</param>
    public static void MapOntologyHelperEndpoints(this RouteGroupBuilder ontologies)
    {
        ontologies.MapPost("/{id:guid}/samples", SamplesAsync).RequireRateLimiting(RateLimits.CredentialTest);
        ontologies.MapPost("/{id:guid}/peek", PeekAsync).RequireRateLimiting(RateLimits.CredentialTest);
        ontologies.MapPost("/{id:guid}/interpret", InterpretAsync).RequireRateLimiting(RateLimits.CredentialTest);
    }

    private static async Task<Results<NotFound, ValidationProblem, Ok<OntologySampleReport>>> SamplesAsync(
        Guid id, OntologySampleDto input, NeuRailDbContext db, IOntologySampleChecker checker, CancellationToken cancellationToken)
    {
        var saved = await db.Ontologies.Where(row => row.Id == id).Select(row => new { row.Document, row.Format }).FirstOrDefaultAsync(cancellationToken);
        if (saved is null)
        {
            return TypedResults.NotFound();
        }

        if (Read(input) is not { } document)
        {
            return Problem("document", "The document has to read without errors before it can be checked on data.");
        }

        // A link's sample pair is masked as Peek masks: by the saved label too, so lowering one without saving shows nothing more.
        var report = await checker.CheckAsync(document, cancellationToken);
        if (OntologySerializer.Read(saved.Document, saved.Format).Document is not { } before)
        {
            return TypedResults.Ok(report);
        }

        var labels = OntologyLabels.SavedLabels(before, document);
        return TypedResults.Ok(report with
        {
            Links = [.. report.Links.Select(link => Stricter(labels, document, link))],
            Suggestions = [.. report.Suggestions.Where(each => MaySuggest(labels, document, each))],
        });
    }

    private static async Task<Results<NotFound, ValidationProblem, Ok<OntologyPeek>>> PeekAsync(
        Guid id, OntologySampleDto input, NeuRailDbContext db, IOntologySampleChecker checker, CancellationToken cancellationToken)
    {
        var saved = await db.Ontologies.Where(row => row.Id == id).Select(row => new { row.Document, row.Format }).FirstOrDefaultAsync(cancellationToken);
        if (saved is null)
        {
            return TypedResults.NotFound();
        }

        if (string.IsNullOrWhiteSpace(input.Thing) || input.Thing.Length > OntologyLimits.MaxNameLength)
        {
            return Problem("thing", "Name the thing to peek at.");
        }

        if (Read(input) is not { } document)
        {
            return Problem("document", "The document has to read without errors before Peek can show its data.");
        }

        try
        {
            // Masked by the stricter of the sent and the saved label of the column each detail reads: a label lowered but
            // not yet saved (so without its reason and audit) shows nothing more, also through a thing not saved yet.
            var peek = await checker.PeekAsync(document, input.Thing, cancellationToken);
            var before = OntologySerializer.Read(saved.Document, saved.Format).Document;
            if (before is null)
            {
                return TypedResults.Ok(peek);
            }

            var labels = OntologyLabels.SavedLabels(before, document, input.Thing);
            return TypedResults.Ok(peek with
            {
                Rows = [.. peek.Rows.Select(row => (IReadOnlyList<OntologyPeekCell>)[.. row.Select(cell => Stricter(labels, cell))])],
            });
        }
        catch (WidgetException exception)
        {
            return Problem("thing", $"{exception.Message} {exception.Recommendation}".Trim());
        }
    }

    private static async Task<Results<NotFound, ValidationProblem, Ok<OntologyInterpretResultDto>>> InterpretAsync(
        Guid id, OntologyInterpretDto input, NeuRailDbContext db, OntologyHelpers helpers, CancellationToken cancellationToken)
    {
        if (!await db.Ontologies.AnyAsync(row => row.Id == id, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        if (string.IsNullOrWhiteSpace(input.Text) || input.Text.Length > OntologyHelpers.MaxTextLength)
        {
            return Problem("text", $"Type a sentence of 1 to {OntologyHelpers.MaxTextLength} characters.");
        }

        if (string.IsNullOrWhiteSpace(input.Assistant) || input.Assistant.Length > 200)
        {
            return Problem("assistant", "Choose an assistant to understand sentences the map doesn't know.");
        }

        var things = input.Things ?? [];
        if (things.Count > 100 || things.Any(thing => thing is null || thing.Length > OntologyLimits.MaxNameLength))
        {
            return Problem("things", "Send at most 100 thing names.");
        }

        try
        {
            var helper = await helpers.ResolveAsync(input.Assistant.Trim(), cancellationToken);
            return TypedResults.Ok(new OntologyInterpretResultDto(await OntologyHelpers.InterpretAsync(helper, input.Text.Trim(), things, cancellationToken)));
        }
        catch (WidgetException exception)
        {
            return Problem("assistant", $"{exception.Message} {exception.Recommendation}".Trim());
        }
    }

    // The first cell is the link's value, the rest are the target's row. The value is the target's identifier, so it is
    // hidden where that is.
    private static OntologyLinkMatch Stricter(Func<string, Dictionary<string, Sensitivity>> saved, OntologyDocument sent, OntologyLinkMatch match)
    {
        if (match.Pair is not { Count: > 0 } pair)
        {
            return match;
        }

        var value = pair[0];
        var target = saved(match.Target);
        value = Stricter(saved(match.Thing), value);
        foreach (var (_, label) in target.Where(each => sent.SlotOf(match.Target, each.Key)?.Identifier == true))
        {
            value = Stricter(new Dictionary<string, Sensitivity> { [value.Detail] = label }, value);
        }

        return match with { Pair = [value, .. pair.Skip(1).Select(cell => Stricter(target, cell))] };
    }

    // A column saved as Confidential is never suggested, also when the editor's text lowered it and isn't saved. The same
    // holds for the ID a link would point at.
    private static bool MaySuggest(Func<string, Dictionary<string, Sensitivity>> saved, OntologyDocument sent, OntologySuggestion suggestion)
    {
        bool IsConfidential(string thing, string? detail) => detail is not null && saved(thing).TryGetValue(detail, out var label) && label == Sensitivity.Confidential;

        return !IsConfidential(suggestion.Thing, suggestion.Detail)
            && (suggestion.Target is not { } target
                || !IsConfidential(target, suggestion.NeedsIdentifier ?? sent.SlotNamesOf(target).FirstOrDefault(detail => sent.SlotOf(target, detail)?.Identifier == true)));
    }

    private static OntologyPeekCell Stricter(Dictionary<string, Sensitivity> saved, OntologyPeekCell cell)
    {
        if (!saved.TryGetValue(cell.Detail, out var label) || label <= cell.Sensitivity)
        {
            return cell;
        }

        return cell with { Sensitivity = label, Value = label == Sensitivity.Confidential && !string.IsNullOrEmpty(cell.Value) ? OntologyPeekCell.Mask : cell.Value };
    }

    // The editor's document, read as the editor reads it; null when it doesn't read or has errors.
    private static OntologyDocument? Read(OntologySampleDto input)
    {
        if (string.IsNullOrEmpty(input.Document) || input.Document.Length > OntologyLimits.MaxBytes || !Enum.IsDefined(input.Format))
        {
            return null;
        }

        var read = OntologySerializer.Read(input.Document, input.Format);
        return read.Issues.Any(issue => issue.Severity == Core.Validation.IssueSeverity.Error) ? null : read.Document;
    }

    private static ValidationProblem Problem(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] }, title: ProblemTitle);
}
