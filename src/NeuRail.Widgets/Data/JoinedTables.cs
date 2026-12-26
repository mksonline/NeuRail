using System.Globalization;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Data;

/// <summary>
/// Reads the things of an ontology and joins them along its confirmed links (R6.13, R10.16, DEC-175): for Data Map's
/// joined table, and for a Hub, which joins the tables linked to it. Each thing is read once, under the ontology; the
/// join itself never reaches a source, so a joined column shows no more than its read.
/// </summary>
internal static class JoinedTables
{
    /// <summary>Plans the join, reads each thing and joins what came back.</summary>
    /// <param name="context">The run context.</param>
    /// <param name="map">The ontology, under its workspace name.</param>
    /// <param name="tables">The linked Data Tables' sources: an ontology one of them names labels its columns here too.</param>
    /// <param name="sources">What may be read; <see langword="null"/> for every source the ontology names.</param>
    /// <param name="rowsOf">The thing to give a row for each of; empty for the one whose links reach the most others.</param>
    /// <param name="forHub">
    /// For a Hub (R10.16, R10.18): a row whose link finds several rows is given once for each, and the reads are shared
    /// with the other steps of the run.
    /// </param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>The joined rows, with what each link found.</returns>
    public static async Task<JoinedRows> ReadAsync(
        IWidgetContext context, OntologyDocument map, IReadOnlyList<TableSource> tables, IReadOnlyCollection<TableSource>? sources, string? rowsOf, bool forHub, CancellationToken cancellationToken)
    {
        var plan = JoinPlan.Of(map, sources, rowsOf);
        var others = await OthersAsync(context, map, tables, cancellationToken);
        Trace(context, TraceKind.Decision, $"One row per {plan.Root}, with {(plan.Links.Count == 0 ? "no links" : string.Join(", ", plan.Links.Select(link => $"{link.From.Name}.{link.Name} \u2192 {link.To.Name}")))}.");

        var source = context.Services.GetRequiredService<IDataTableSource>();
        var reads = new Dictionary<string, Table>(StringComparer.Ordinal);
        foreach (var thing in plan.Things.Values)
        {
            Trace(context, TraceKind.Query, $"Reading {thing.Name} from {thing.Source}.", new Dictionary<string, string> { ["query"] = thing.Statement });
            if (forHub)
            {
                // A Hub's reads stop where its agent's do, for a run that pauses before every query.
                await context.WaitAtBreakpointAsync(Models.HubAnswers.BeforeQuery, cancellationToken);
            }

            var table = await source.ReadAsync(thing.Query with { Report = context.ReportIssue, ShareInRun = forHub }, cancellationToken);
            reads[thing.Name] = Raised(thing, table, map, others);
        }

        var joined = JoinedRows.Join(plan, reads, expand: forHub);
        foreach (var match in joined.Matches)
        {
            Trace(context, TraceKind.Output, string.Create(CultureInfo.InvariantCulture, $"{match.Link.Prefix} \u2192 {match.Link.To.Name}: {match.Matched} of {match.Checked}."));
        }

        Report(context, plan, joined);
        return joined;
    }

    // The ontologies the linked Data Tables name themselves, by source: what they call Confidential is so here too.
    private static async Task<IReadOnlyList<(string Source, OntologyColumnLabels Labels)>> OthersAsync(
        IWidgetContext context, OntologyDocument map, IReadOnlyList<TableSource> tables, CancellationToken cancellationToken)
    {
        var ontologies = context.Services.GetRequiredService<IOntologies>();
        var others = new List<(string Source, OntologyColumnLabels Labels)>();
        foreach (var named in tables.Where(table => table.Ontology is not null && !string.Equals(table.Ontology, map.Name, StringComparison.OrdinalIgnoreCase)).GroupBy(table => table.Ontology!, StringComparer.OrdinalIgnoreCase))
        {
            var labels = new OntologyColumnLabels(await FindAsync(ontologies, named.Key, cancellationToken));
            others.AddRange(named.Select(table => OntologyTableKey.SourceOf(table.Source)).Distinct(StringComparer.Ordinal).Select(source => (source, labels)));
        }

        return others;
    }

    private static Table Raised(JoinThing thing, Table table, OntologyDocument map, IReadOnlyList<(string Source, OntologyColumnLabels Labels)> others)
    {
        if (OntologyTableKey.Of(map, thing.Name) is not { } home || others.Count == 0)
        {
            return table;
        }

        var columns = table.Columns.ToArray();
        foreach (var (_, labels) in others.Where(other => other.Source == home.Source))
        {
            foreach (var (column, at) in thing.Columns.Select(column => (column, thing.IndexOf(table, column))).Where(each => each.Item2 >= 0))
            {
                columns[at] = columns[at] with { Sensitivity = JoinedRows.Stricter(columns[at].Sensitivity, labels.On(home, column)) ?? columns[at].Sensitivity };
            }
        }

        return table.With(columns, table.Rows, table.Sources);
    }

    // Rows that may be missing are a warning; a link the map has and a row can't follow is worth knowing, no more.
    private static void Report(IWidgetContext context, JoinPlan plan, JoinedRows joined)
    {
        var said = joined.Notes.ToList();
        if (plan.LeftOut.Count > 0)
        {
            said.Add($"Not joined: {string.Join("; ", plan.LeftOut)}.");
        }

        if (said.Count == 0)
        {
            return;
        }

        const string Recommendation = "Check data on the map shows what each link finds. Link every table the joined table needs, or none to use them all.";
        var message = string.Join(' ', said);
        context.ReportIssue(joined.Notes.Count > 0
            ? ValidationIssue.Warning(IssueCodes.JoinedDataIncomplete, message, Recommendation)
            : ValidationIssue.Info(IssueCodes.JoinedDataIncomplete, message, Recommendation));
    }

    private static async Task<OntologyDocument> FindAsync(IOntologies ontologies, string name, CancellationToken cancellationToken) =>
        await ontologies.FindAsync(name, cancellationToken)
            ?? throw new WidgetException($"This workspace has no ontology named \"{name}\".", "Pick another in the Ontology field, or create it there.");

    private static void Trace(IWidgetContext context, TraceKind kind, string message, IReadOnlyDictionary<string, string>? details = null) =>
        context.RaiseTrace(TraceEntry.Create(kind, message, details));
}
