using System.Globalization;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Data;
using NeuRail.Widgets.Numbers;
using NeuRail.Widgets.Shared.ModelCalls;

namespace NeuRail.Widgets.Models;

/// <summary>
/// The tables linked to a Hub as one table (R10.16, R10.19, DEC-175): each thing read once and joined along the
/// Blueprint's confirmed links, by NeuRail and with no model. For the Hub's Table output, and for the totals its agent
/// asks for.
/// </summary>
internal static class HubTables
{
    /// <summary>Joins the tables linked to a Hub.</summary>
    /// <param name="context">The run context.</param>
    /// <param name="hub">What is linked.</param>
    /// <param name="rowsOf">The thing to give a row for each of; empty for the one whose links reach the most others.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>The joined rows.</returns>
    /// <exception cref="WidgetException">No table is linked, nothing says how the tables link, or no thing has that name.</exception>
    public static async Task<JoinedRows> JoinAsync(IWidgetContext context, HubValue hub, string? rowsOf, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(hub);
        if (hub.Tables.Count == 0)
        {
            throw new WidgetException("The Hub has no tables to join.", "Link Data Tables' Source output to the Hub's Tables input.");
        }

        return await JoinedTables.ReadAsync(context, await MapAsync(context, hub, cancellationToken), hub.Tables, hub.Tables, rowsOf, forHub: true, cancellationToken);
    }

    /// <summary>
    /// The totals tool for a Hub's agent; none when the Hub links no table that can be joined, which is no failure: the
    /// agent then answers from the rows it is shown, as before.
    /// </summary>
    /// <param name="context">The run context.</param>
    /// <param name="hub">What is linked.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>The tool, or <see langword="null"/>.</returns>
    public static async Task<HubTotals?> TotalsAsync(IWidgetContext context, HubValue hub, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(hub);
        if (!hub.Tables.Any(table => table.Query is null))
        {
            return null;
        }

        try
        {
            // Nothing is read here: the rows are joined when the agent first asks for a total.
            var plan = JoinPlan.Of(await MapAsync(context, hub, cancellationToken), hub.Tables, null);
            return new HubTotals(plan.Root, JoinedRows.ColumnsOf(plan), (rowsOf, cancel) => JoinAsync(context, hub, rowsOf, cancel))
            {
                Joins = new HashSet<string>(plan.Links.Select(link => link.To.Name).Prepend(plan.Root), StringComparer.Ordinal),
            };
        }
        catch (WidgetException)
        {
            return null;
        }
    }

    // Every read is checked against the tables' own ontology, else the linked Blueprint's, as the agent's reads are.
    private static async Task<OntologyDocument> MapAsync(IWidgetContext context, HubValue hub, CancellationToken cancellationToken)
    {
        var name = hub.Tables.Select(table => table.Ontology).FirstOrDefault(each => !string.IsNullOrWhiteSpace(each));
        var ontology = await HubAnswers.OntologyOfAsync(context, hub, name, cancellationToken)
            ?? throw new WidgetException("The Hub can't join the linked tables: nothing says what they mean or how they link.", "Set the Data Tables' ontology, or link a Data Map to the Hub's Blueprint input.");
        return ontology with { Name = name ?? ontology.Name };
    }
}

/// <summary>
/// What a Hub gives its agent to work out totals (R10.17, Q6): NeuRail groups, filters and totals every row of the
/// joined tables and the model gets the result, so a sum over 5,000 rows is exact and costs a few lines of text. It
/// changes nothing and reads only what the Hub links, so it needs no approval. It reads no Confidential column: a
/// call whose formulas, groups or condition name one is refused before anything is worked out. A masked total would be
/// of no use to the model, and what comes back beside it (which rows there are, how many, where a formula failed) would
/// tell the column's values to a model that asks often enough.
/// </summary>
internal sealed class HubTotals : IModelCallable
{
    /// <summary>The name the model calls it by.</summary>
    public const string ToolName = "totals";

    /// <summary>The most formulas in one call.</summary>
    public const int MaxFormulas = 10;

    private const string Formulas = "formulas";
    private const string GroupBy = "group_by";
    private const string Where = "where";
    private const string RowsOf = "one_row_per";

    private readonly string _root;
    private readonly IReadOnlyList<string> _columns;
    private readonly Func<string?, CancellationToken, Task<JoinedRows>> _join;
    private readonly Dictionary<string, JoinedRows> _joined = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _things = new(StringComparer.Ordinal);
    private readonly List<string> _notes = [];

    /// <summary>Creates the tool; nothing is read until it is called.</summary>
    /// <param name="root">The thing each row of the joined table is about, unless a call names another.</param>
    /// <param name="columns">The joined table's columns.</param>
    /// <param name="join">Reads and joins the Hub's tables, with a row for each of the thing named, or of <paramref name="root"/>.</param>
    public HubTotals(string root, IReadOnlyList<string> columns, Func<string?, CancellationToken, Task<JoinedRows>> join)
    {
        _root = root;
        _columns = columns;
        _join = join;
    }

    /// <summary>The thing each row of the joined table is about, unless a call names another.</summary>
    public string Root => _root;

    /// <summary>The things the joined table holds, so the totals are of their every row.</summary>
    public IReadOnlySet<string> Joins { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>How many calls gave a result.</summary>
    public int Answered { get; private set; }

    /// <summary>What an answer that used the totals must say with them: the rows a limit left out, with both numbers.</summary>
    public IReadOnlyList<string> Notes => _notes;

    /// <summary>The things whose rows the totals given were of.</summary>
    public IReadOnlyCollection<string> Things => _things;

    /// <inheritdoc />
    public string Name => ToolName;

    /// <inheritdoc />
    public string Description => string.Create(
        CultureInfo.InvariantCulture,
        $"Works out totals over every row of the linked tables, which are joined into one table with one row per {_root} and the columns: {string.Join(", ", _columns)}. Use it for every sum, count, average, smallest or largest value, and to count or total only some rows: the rows shown in the question may be only the first ones. It changes nothing.");

    /// <inheritdoc />
    public IReadOnlyList<ToolInput> Inputs { get; } =
    [
        new(Formulas, "What to work out, one per line, written as name = formula. A formula uses sum, count, avg, min or max over a column, such as: total = sum(bonus_amount)"),
        new(GroupBy, "Optional. The columns to give one row for each value of, separated by commas, such as: department_name. Empty gives one row over all rows."),
        new(Where, "Optional. A condition a row must meet to be counted, such as: bonus_year = 2026 and department_name = \"Sales\""),
        new(RowsOf, "Optional. The thing each row is about, when the totals are of another thing's rows than the one named above, such as: Salary. The columns then differ: a wrong column name is answered with the right ones."),
    ];

    /// <inheritdoc />
    public IReadOnlySet<string> Optional { get; } = new HashSet<string>(StringComparer.Ordinal) { GroupBy, Where, RowsOf };

    /// <inheritdoc />
    public bool OnlyReads => true;

    /// <inheritdoc />
    public bool MayUseNetwork => false;

    /// <inheritdoc />
    public async Task<ModelCallResult> CallAsync(IReadOnlyDictionary<string, string> inputs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        JoinedRows? joined = null;
        try
        {
            joined = await JoinedAsync(inputs.GetValueOrDefault(RowsOf), cancellationToken);
            var formulas = Lines(inputs.GetValueOrDefault(Formulas), '\n', ';').Select(Formula).ToList();
            if (formulas.Count is 0 or > MaxFormulas)
            {
                return ModelCallResult.Error(formulas.Count == 0 ? "No formula was given." : $"At most {MaxFormulas} formulas fit in one call.", "Write one per line, such as: total = sum(bonus_amount)");
            }

            // Nothing of a Confidential column is worked out for the model: not a total, not a group, not which rows
            // meet a condition. Each would say something of its values, and a failure would too.
            var asked = string.Join('\n', inputs.GetValueOrDefault(Formulas), inputs.GetValueOrDefault(GroupBy), inputs.GetValueOrDefault(Where));
            if (Calculation.SecretsIn(asked, joined.Table) is [var secret, ..])
            {
                return ModelCallResult.Error($"{secret} is Confidential, so the totals can't read it.", "Leave it out of the formulas, the groups and the condition, and say that it can't be totalled here.");
            }

            var keys = Lines(inputs.GetValueOrDefault(GroupBy), ',').Select(key => Calculation.ParseColumn(key) ?? throw new WidgetException($"\"{Short(key)}\" isn't a column.", string.Empty)).ToList();
            var calculation = new Calculation([(joined.Table.Name, joined.Table)], [], JoinKind.Inner, keys, formulas, cancellationToken, inputs.GetValueOrDefault(Where), oneGroup: keys.Count == 0);
            var result = calculation.Run("Totals");
            Answered++;
            Used(joined);
            var text = (string)BuiltInDataTypes.TableToText.Convert(result);
            var said = result.Rows.Count > TableLimits.TextRows
                ? string.Create(CultureInfo.InvariantCulture, $"{text}\n(Only the first {TableLimits.TextRows:N0} of {result.Rows.Count:N0} rows are shown. Group by fewer columns to see them all.)")
                : result.Rows.Count == 0 ? "No row meets the condition." : text;

            // What the join left out or gave more than once goes with the numbers, so the model can say so or ask another way.
            return new ModelCallResult(joined.Notes.Count == 0 ? said : $"{said}\n\nMind: {string.Join(" ", joined.Notes)}");
        }
        catch (WidgetException exception)
        {
            // What is wrong with the call is the model's to read and put right: the step goes on.
            return ModelCallResult.Error(exception.Message, joined is null ? exception.Recommendation : $"{exception.Recommendation} The columns are: {Columns(joined)}.".Trim());
        }
    }

    private async Task<JoinedRows> JoinedAsync(string? rowsOf, CancellationToken cancellationToken)
    {
        var wanted = rowsOf?.Trim() is { Length: > 0 } named && !string.Equals(named, _root, StringComparison.OrdinalIgnoreCase) ? Short(named) : null;
        if (!_joined.TryGetValue(wanted ?? string.Empty, out var joined))
        {
            _joined[wanted ?? string.Empty] = joined = await _join(wanted, cancellationToken);
        }

        return joined;
    }

    // What the answer says with the totals: whose rows they are of, and what the join itself cut.
    private void Used(JoinedRows joined)
    {
        _things.UnionWith(joined.Things);
        var cut = joined.Table.Cut;
        var notes = joined.Notes.Where(note => cut is null || !note.Contains(cut, StringComparison.Ordinal)).Prepend(cut is null ? null : $"The totals are of {cut} only.").OfType<string>();

        // The filter looks at the list as it grows, so a note that comes twice is kept once.
        foreach (var note in notes.Where(note => !_notes.Contains(note)))
        {
            _notes.Add(note);
        }
    }

    // What the model wrote goes back to it, and into the run's record, cut short and on one line.
    private static string Short(string text)
    {
        var line = string.Concat(text.Where(character => !char.IsControl(character)));
        return line.Length <= 64 ? line : line[..64];
    }

    private static string Columns(JoinedRows joined) => string.Join(", ", joined.Table.Columns.Select(column => column.Name));

    // "name = formula"; a line with no name of its own is called value1, value2 and so on.
    private static (string Column, string Formula) Formula(string line, int index)
    {
        var at = line.IndexOf('=', StringComparison.Ordinal);
        var name = at > 0 ? line[..at].Trim() : string.Empty;
        return ReferenceNames.IsValid(name) && at < line.Length - 1 && line[at + 1] != '='
            ? (name, line[(at + 1)..].Trim())
            : (string.Create(CultureInfo.InvariantCulture, $"value{index + 1}"), line);
    }

    private static IEnumerable<string> Lines(string? text, params char[] separators) =>
        (text ?? string.Empty).Split(separators, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
}
