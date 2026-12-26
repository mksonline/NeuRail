using System.Globalization;
using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Data;

/// <summary>
/// A map of the things in the linked sources and how they connect (R2.21, C6): a view onto a shared workspace
/// ontology (Q-O6). Link Data Tables (their Source output) and Data Sources (their Knowledge output) into it; the
/// ontology field opens the Data Map editor, which drafts the sources' things. A run passes the ontology downstream.
/// </summary>
[Widget(TypeId, "Data Map", WidgetCategories.Gather, Icon = "Hub", Keywords = "ontology, schema, relationships, entities, meaning",
    Description = "Describes what your linked data means and how it connects, as things and links on a map.")]
public sealed class DataMapWidget : WidgetBase
{
    /// <summary>The widget's type id.</summary>
    public const string TypeId = "flowchemy.data-map";

    /// <summary>The tables to describe, from Data Tables' Source output.</summary>
    [Input("Tables", Multiple = true, Required = false, Description = "Link Data Tables' Source output: their tables become things on the map, and the joined table reads only the tables linked.")]
    public Input<TableSource> Tables { get; } = new();

    /// <summary>The document stores to describe, from Data Sources' Knowledge output.</summary>
    [Input("Documents", Multiple = true, Required = false, Description = "Link Data Sources' Knowledge output: what their documents are about becomes things on the map.")]
    public Input<Knowledge> Documents { get; } = new();

    /// <summary>The ontology the map shows.</summary>
    [Output("Ontology", Description = "What the data means and how it connects. Link it to Chat so it asks the right source and joins on confirmed links only.")]
    public Output<OntologyDocument> Ontology { get; } = new();

    /// <summary>The rows of one thing with what its links find beside them (R6.13).</summary>
    [Output("Joined table", Description = "One row per thing, such as an employee, with what its confirmed links find in the other tables, files and folders. Read only when linked.")]
    public Output<Table> Joined { get; } = new();

    /// <summary>The workspace ontology this map edits, as <c>$onto:Name</c>.</summary>
    [Property("Ontology", Required = true, Editor = Editors.Ontology, Placeholder = "e.g. $onto:Sales",
        Description = "The workspace ontology this map shows and edits. Open the map to name things and draw links.")]
    public string? OntologyName { get; set; }

    /// <summary>The thing <see cref="Joined"/> has a row for each of; empty for the one whose links reach the most others.</summary>
    [Property("One row per", Placeholder = "e.g. Employee",
        Description = "For the joined table: the thing each row is about. Empty: the thing whose links reach the most others.")]
    public string? RowsOf { get; set; }

    /// <inheritdoc />
    public override IEnumerable<ValidationIssue> Validate()
    {
        if (OntologyField.Check(OntologyName, "ontologyName") is { } issue)
        {
            yield return issue;
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        // Validation has already asked for the name: it is required and a single $onto: reference.
        var name = OntologyField.NameOf(OntologyName) ?? string.Empty;
        var document = await FindAsync(context.Services.GetRequiredService<IOntologies>(), name, cancellationToken);

        // The output carries the workspace name the ontology is saved under, not the document's own name, so Chat checks
        // its reads against this ontology when no linked Data Table names one (M12e).
        var map = document with { Name = name };
        context.Set(Ontology, map);

        // Rows only when they are wanted, as for a Data Table (DEC-067).
        if (context.IsLinked(Joined))
        {
            context.Set(Joined, await JoinAsync(context, map, cancellationToken));
        }
    }

    // Reads each thing of the plan once, under this map's ontology, and joins what came back: the join itself never
    // reaches a source, so a joined column shows no more than its read.
    private async Task<Table> JoinAsync(IWidgetContext context, OntologyDocument map, CancellationToken cancellationToken)
    {
        var tables = context.GetAll(Tables);
        var documents = context.GetAll(Documents);

        // What is linked is what is read (R9.1): a Data Table opens its own table, a Data Source the files of its store
        // or folder. With nothing linked, the map reads every source it names.
        TableSource[] sources = [.. tables, .. documents.SelectMany(knowledge => Opened(map, knowledge))];
        var plan = JoinPlan.Of(map, tables.Count + documents.Count == 0 ? null : sources, RowsOf);
        var others = await OthersAsync(context, map, tables, cancellationToken);
        Trace(context, TraceKind.Decision, $"One row per {plan.Root}, with {(plan.Links.Count == 0 ? "no links" : string.Join(", ", plan.Links.Select(link => $"{link.From.Name}.{link.Name} → {link.To.Name}")))}.");

        var source = context.Services.GetRequiredService<IDataTableSource>();
        var reads = new Dictionary<string, Table>(StringComparer.Ordinal);
        foreach (var thing in plan.Things.Values)
        {
            Trace(context, TraceKind.Query, $"Reading {thing.Name} from {thing.Source}.", new Dictionary<string, string> { ["query"] = thing.Statement });
            var table = await source.ReadAsync(thing.Query with { Report = context.ReportIssue }, cancellationToken);
            reads[thing.Name] = Raised(thing, table, map, others);
        }

        var joined = JoinedRows.Join(plan, reads);
        foreach (var match in joined.Matches)
        {
            Trace(context, TraceKind.Output, string.Create(CultureInfo.InvariantCulture, $"{match.Link.Prefix} → {match.Link.To.Name}: {match.Matched} of {match.Checked}."));
        }

        Report(context, plan, joined);
        return joined.Table;
    }

    // The map's things that live in a Data Source's store, in its folder and of its file types, each as a table of its own.
    private static IEnumerable<TableSource> Opened(OntologyDocument map, Knowledge knowledge)
    {
        var store = ReferenceSyntax.Store.Reference(knowledge.Store);
        return map.Classes.Keys.Select(thing => map.HomeOf(thing))
            .Where(home => home is { } at && string.Equals(OntologyTableKey.SourceOf(at.Source), OntologyTableKey.SourceOf(store), StringComparison.Ordinal)
                && knowledge.Covers(SheetPath.Split(at.Table).Path.Replace('\\', '/').Trim('/')))
            .Select(home => new TableSource(store, home!.Value.Table))
            .Distinct();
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
}
