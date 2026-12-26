using System.Globalization;
using System.Text;
using NeuRail.Core.Data;
using NeuRail.Core.References;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Ontology;

/// <summary>
/// What a model is told about the data (spec §5.6): the confirmed things a question touches, their details (Confidential
/// ones named but never their values), where they live and the confirmed links between them, within a token budget.
/// Drafts are never in it. Built by <see cref="OntologyContextPackBuilder"/>.
/// </summary>
/// <param name="Text">The pack as the model reads it.</param>
/// <param name="Things">The things in it, in the ontology's order.</param>
/// <param name="Links">The confirmed links between them.</param>
/// <param name="Truncated">Whether the budget cut it.</param>
public sealed record OntologyContextPack(string Text, IReadOnlyList<string> Things, IReadOnlyList<OntologyPackLink> Links, bool Truncated);

/// <summary>A confirmed link in a context pack: each <paramref name="From"/> has one or many <paramref name="To"/> through <paramref name="Name"/>.</summary>
/// <param name="From">The thing the link belongs to.</param>
/// <param name="Name">The link's name.</param>
/// <param name="To">The thing it points to.</param>
/// <param name="Many">Whether each one has many.</param>
public sealed record OntologyPackLink(string From, string Name, string To, bool Many)
{
    /// <summary>What its arrow says, such as "reports to"; <see langword="null"/> when nobody worded it.</summary>
    public string? Title { get; init; }

    /// <summary>What the far end is called here, such as "Manager"; <see langword="null"/> when that is just the target's name.</summary>
    public string? Role { get; init; }

    /// <summary>Gets the words between the two ends: the title, or the link's name.</summary>
    public string Wording => Title ?? Name;
}

/// <summary>
/// A read Chat plans for a thing (spec §5.6): a template query of the thing's confirmed details only, under the
/// ontology, so QueryGuard and the confirmed-only rule check it again where it runs. Nothing from the question enters
/// the query: only names the ontology confirmed.
/// </summary>
/// <param name="Thing">The thing read.</param>
/// <param name="Source">Where it lives, as <c>neurail.source</c> names it.</param>
/// <param name="Query">The read.</param>
/// <param name="Statement">The query as Explain shows it.</param>
public sealed record OntologyPlannedRead(string Thing, string Source, DataTableQuery Query, string Statement);

/// <summary>Builds <see cref="OntologyContextPack"/>s and the reads that go with them (spec §5.6).</summary>
public static class OntologyContextPackBuilder
{
    /// <summary>The default budget, in tokens (plan §7).</summary>
    public const int DefaultBudgetTokens = 1_500;

    /// <summary>The characters counted per token when the budget is applied (a common estimate for English).</summary>
    public const int CharactersPerToken = 4;

    /// <summary>What Chat looks at for a question: the things it names (<see cref="Named"/>), or every confirmed thing when it names none.</summary>
    /// <param name="document">The ontology.</param>
    /// <param name="question">The question.</param>
    /// <returns>The things, in the ontology's order.</returns>
    public static IReadOnlyList<string> Touched(OntologyDocument document, string question) =>
        Named(document, question) is { Count: > 0 } named ? named : [.. document.Classes.Where(pair => pair.Value.IsConfirmed).Select(pair => pair.Key)];

    /// <summary>
    /// The confirmed things a question names: by name, alias or label, by a confirmed detail's name or alias, or by a
    /// confirmed link, which touches both its ends: by its alias, by the name of its far end when that isn't just the
    /// target's ("manager"), or by a wording with a word of its own ("reports to", not "has"). Matched word by word with
    /// simple endings ignored (customers, invoiced).
    /// </summary>
    /// <param name="document">The ontology.</param>
    /// <param name="question">The question.</param>
    /// <param name="drafts">Whether drafts count as if they were confirmed, to say which ones the question names.</param>
    /// <returns>The things, in the ontology's order; empty when it names none.</returns>
    public static IReadOnlyList<string> Named(OntologyDocument document, string question, bool drafts = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(question);
        var words = Stems(question).ToHashSet(StringComparer.Ordinal);
        var confirmed = document.Classes.Where(pair => drafts || pair.Value.IsConfirmed).Select(pair => pair.Key).ToList();
        bool Counts(string thing, string detail) => drafts || document.IsConfirmed(thing, detail);
        bool Mentioned(string? name) => name is { Length: > 0 } && Stems(name) is { Count: > 0 } parts && parts.All(words.Contains);
        var touched = confirmed.Where(thing =>
        {
            var definition = document.Classes.Find(thing)!;
            return Mentioned(thing) || definition.Aliases.Any(Mentioned) || Mentioned(definition.Annotation(OntologyAnnotations.Label))
                || document.SlotNamesOf(thing).Any(detail => detail.Length >= 4 && Counts(thing, detail)
                    && document.SlotOf(thing, detail) is { } slot && !document.IsLink(slot) && Mentioned(detail))
                || document.SlotNamesOf(thing).Any(detail => Counts(thing, detail)
                    && document.SlotOf(thing, detail) is { } slot && !document.IsLink(slot) && slot.Aliases.Any(Mentioned));
        }).ToHashSet(StringComparer.Ordinal);
        foreach (var link in Links(document, confirmed, drafts))
        {
            if (document.SlotOf(link.From, link.Name)!.Aliases.Any(Mentioned)
                || (link.Role is not null && link.Name.Length >= 3 && Mentioned(link.Name))
                || (OwnWords(link.Title) is { } wording && Mentioned(wording)))
            {
                touched.Add(link.From);
                touched.Add(link.To);
            }
        }

        return [.. confirmed.Where(touched.Contains)];
    }

    // Words that join any two things, so they don't say which link a question means.
    private static readonly HashSet<string> CommonWords = new(
        ["has", "have", "is", "are", "belongs", "to", "of", "in", "on", "for", "the", "a", "an"], StringComparer.OrdinalIgnoreCase);

    // A wording without its common words; null when no word of four letters or more is left.
    private static string? OwnWords(string? title)
    {
        var own = (title ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(word => !CommonWords.Contains(word)).ToList();
        return own.Exists(word => word.Length >= 4) ? string.Join(' ', own) : null;
    }

    /// <summary>The context pack for a question.</summary>
    /// <param name="document">The ontology.</param>
    /// <param name="question">The question.</param>
    /// <param name="budgetTokens">The budget, in tokens; at least 100.</param>
    /// <returns>The pack.</returns>
    public static OntologyContextPack Build(OntologyDocument document, string question, int budgetTokens = DefaultBudgetTokens) =>
        Build(document, Touched(document ?? throw new ArgumentNullException(nameof(document)), question), budgetTokens);

    /// <summary>
    /// The context pack of the things a model may know about (R9.2): for a widget that reads data, the things it can
    /// read, so the model is told of nothing else. A link is in the pack only when both its ends are.
    /// </summary>
    /// <param name="document">The ontology.</param>
    /// <param name="things">The things to tell of; those that aren't confirmed things of the ontology are left out.</param>
    /// <param name="budgetTokens">The budget, in tokens; at least 100.</param>
    /// <returns>The pack, with its things in the ontology's order.</returns>
    public static OntologyContextPack Build(OntologyDocument document, IReadOnlyCollection<string> things, int budgetTokens = DefaultBudgetTokens)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(things);
        ArgumentOutOfRangeException.ThrowIfLessThan(budgetTokens, 100);
        var told = things.ToHashSet(StringComparer.Ordinal);
        things = [.. document.Classes.Where(pair => pair.Value.IsConfirmed && told.Contains(pair.Key)).Select(pair => pair.Key)];
        var links = Links(document, [.. things]);
        var budget = budgetTokens * CharactersPerToken;
        var text = new StringBuilder("Data the question may need (confirmed by people; anything else is unknown):");
        if (document.Name is { Length: > 0 } name)
        {
            text.Append(" ontology ").Append(OneLine(name)).Append('.');
        }

        var lines = things.Select(thing => Line(document, thing)).ToList();
        if (links.Count > 0)
        {
            lines.Add("Links (join only on these):");
            lines.AddRange(links.Select(link => LinkLine(document, link)));
        }

        var truncated = false;
        foreach (var line in lines.Select(OneLine))
        {
            if (text.Length + line.Length + 1 > budget)
            {
                truncated = true;
                break;
            }

            text.Append('\n').Append(line);
        }

        if (truncated)
        {
            text.Append("\n(More was left out to fit.)");
        }

        return new OntologyContextPack(text.ToString(), [.. things], links, truncated);
    }

    /// <summary>
    /// The reads for the things a question touches (spec §5.6): one per thing that says where it lives, each read under
    /// the ontology so only confirmed details come back.
    /// <para>
    /// With <paramref name="sources"/>, a thing is read only when its own table, file or sheet is linked (R9.1): one of
    /// them names it, as <see cref="OntologyQueryRule.ReadOf"/> takes a table for a thing's (two schemas must agree, and a
    /// name that fits two tables fits none). A link to another table of the same source opens nothing, and neither does
    /// one that reads a query (<see cref="TableSource.Query"/>). The read is then of the linked table as its link writes
    /// it, so no table is asked for that wasn't linked.
    /// </para>
    /// </summary>
    /// <param name="document">The ontology.</param>
    /// <param name="things">The things, such as those a question touches.</param>
    /// <param name="sources">The tables linked to the widget, or <see langword="null"/> to allow every table the ontology names.</param>
    /// <param name="ontology">The ontology's workspace name, which the read checks against; <see langword="null"/> for the sources' own.</param>
    /// <param name="maxRows">The most rows per read.</param>
    /// <returns>
    /// The reads, and one reason per thing that can't be read, in the order of <paramref name="things"/>: the thing, then
    /// why. A reason is one line, whatever the ontology's names hold, since it is shown and may reach a model.
    /// </returns>
    public static (IReadOnlyList<OntologyPlannedRead> Reads, IReadOnlyList<string> Skipped) Reads(
        OntologyDocument document, IEnumerable<string> things, IReadOnlyCollection<TableSource>? sources, string? ontology, int maxRows)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(things);
        var reads = new List<OntologyPlannedRead>();
        var skipped = new List<string>();
        foreach (var thing in things)
        {
            if (document.Classes.Find(thing) is not { } definition || !definition.IsConfirmed)
            {
                skipped.Add($"{Shown(thing)}: not confirmed");
                continue;
            }

            if (definition.Annotation(OntologyAnnotations.Source) is not { Length: > 0 } source || definition.Annotation(OntologyAnnotations.Table) is not { Length: > 0 } table)
            {
                skipped.Add($"{Shown(thing)}: no source or table");
                continue;
            }

            var linked = sources?.FirstOrDefault(each => Opens(document, each, thing));
            if (sources is not null && linked is null)
            {
                skipped.Add($"{Shown(thing)}: its table {Shown(table)} in {Shown(source)} isn't linked{SheetHint(sources, source, table)}");
                continue;
            }

            var name = linked?.Ontology ?? ontology;
            if (string.IsNullOrWhiteSpace(name))
            {
                skipped.Add($"{Shown(thing)}: no ontology to check the read against");
                continue;
            }

            var columns = Columns(document, thing);
            if (columns.Count == 0)
            {
                skipped.Add($"{Shown(thing)}: no confirmed details");
                continue;
            }

            // Through the link as it is written: what was linked is what is asked for.
            var (from, read) = linked is null ? (source, table) : (linked.Source, linked.Table!);
            var query = QueryFor(from, read, maxRows);
            if (query is null)
            {
                skipped.Add($"{Shown(thing)}: only CSV files, Excel sheets and folders are read as tables");
                continue;
            }

            reads.Add(new OntologyPlannedRead(
                thing,
                source,
                query with { Ontology = name, Thing = thing, Name = thing, Floor = Floor(sources, source) },
                document.ValuesOf(thing) is not null
                    ? string.Create(CultureInfo.InvariantCulture, $"SELECT DISTINCT {columns[0]} FROM {read} (at most {maxRows} values)")
                    : string.Create(CultureInfo.InvariantCulture, $"SELECT {string.Join(", ", columns)} FROM {read} (at most {maxRows} rows, confirmed details only)")));
        }

        return (reads, skipped);
    }

    // A link opens a thing when a read of the linked table itself, for that thing, is one the ontology's own rule takes:
    // the rule that checks the read where it runs, never a looser comparison (OntologyTableKey finds labels, and says
    // itself that it doesn't say what may be read). A link that reads a query names no table, so it opens no thing.
    // A database's table has a schema at most: a name with another database in it is no table a read takes.
    // A source is a store's reference or a credential's name, never a text with a reference somewhere in it.
    private static bool Opens(OntologyDocument document, TableSource linked, string thing) =>
        linked.Query is null && linked.Table is { Length: > 0 } table
        && (linked.IsFile || table.Split('.').Length <= 2)
        && string.Equals(SourceOf(linked.Source), linked.Source, StringComparison.Ordinal)
        && new OntologyQueryRule(document, linked.Source).ReadOf(table, thing) is not null;

    // A source as a read names it: the one store a text refers to, or the credential's name.
    private static string SourceOf(string source) =>
        ReferenceSyntax.Store.ReferencedNames(source) is [var store] ? ReferenceSyntax.Store.Reference(store) : source;

    // A workbook linked with no sheet named is read by its first sheet, and only the file knows which that is.
    private static string SheetHint(IReadOnlyCollection<TableSource> sources, string source, string table) =>
        SheetPath.Split(table) is { Sheet: not null, Path: var path }
        && sources.Any(each => each.Query is null && string.Equals(each.Table, path, StringComparison.OrdinalIgnoreCase)
            && string.Equals(SourceOf(each.Source), SourceOf(source), StringComparison.OrdinalIgnoreCase))
            ? " (a Data Table reads the workbook with no sheet named: name the sheet)"
            : string.Empty;

    // Two Data Tables on one source may set different floors: the stricter one holds for every read of it.
    private static Sensitivity? Floor(IReadOnlyCollection<TableSource>? sources, string source) =>
        sources?.Where(each => string.Equals(SourceOf(each.Source), SourceOf(source), StringComparison.OrdinalIgnoreCase)).Max(each => each.Floor);

    /// <summary>
    /// How a thing's table is read, as <c>neurail.source</c> and <c>neurail.table</c> name it: a database table, or a CSV
    /// or TSV file, an Excel sheet or a folder's files (<see cref="StoreFolder"/>) in a document store; <see langword="null"/>
    /// for a document that isn't a table.
    /// </summary>
    /// <param name="source">The source: a database credential's name or a <c>$store:</c> reference.</param>
    /// <param name="table">The table, or the file's path in the store, with its sheet for a workbook (<see cref="SheetPath"/>).</param>
    /// <param name="maxRows">The most rows.</param>
    /// <returns>The read.</returns>
    public static DataTableQuery? QueryFor(string source, string table, int maxRows)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(table);
        if (ReferenceSyntax.Store.ReferencedNames(source) is [var store])
        {
            if (StoreFolder.IsFolder(table))
            {
                return new DataTableQuery { Store = store, Path = StoreFolder.Of(table), MaxRows = maxRows };
            }

            // A workbook with no sheet isn't one table, so it is skipped rather than guessed.
            var (path, sheet) = SheetPath.Split(table);
            return sheet is not null || (TableFiles.CanRead(path) && !SheetPath.IsWorkbook(path))
                ? new DataTableQuery { Store = store, Path = path, Sheet = sheet, MaxRows = maxRows }
                : null;
        }

        return new DataTableQuery { Connection = new CredentialRef(source), Table = table, MaxRows = maxRows };
    }

    // The columns a read of the thing returns, as the confirmed-only rule selects them: its confirmed details and the
    // columns of its confirmed links (so rows of two things can be matched), by the column they read. A thing made from a
    // column gives that column only.
    private static List<string> Columns(OntologyDocument document, string thing) =>
    [
        .. document.SlotNamesOf(thing)
            .Where(detail => document.IsConfirmed(thing, detail) && document.SlotOf(thing, detail) is not null)
            .Select(detail => OntologyNames.ColumnOf(detail, document.SlotOf(thing, detail)!))
            .Where(column => document.ValuesOf(thing) is not { } only || string.Equals(column, only, StringComparison.OrdinalIgnoreCase)),
    ];

    // What the ontology says is one line of the pack: a line break in a name, a wording or a meaning would let it write
    // lines of its own.
    // A document with errors can still be saved, so a title or alias can be far longer than the validator allows.
    private static string Alias(string alias) => Cut(alias, OntologyLimits.MaxNameLength);

    private static string Cut(string text, int length) => text.Length <= length ? text : string.Concat(text.AsSpan(0, length - 1), "…");

    // A name of the ontology as a reason shows it: one line of a name's length, so it can't write lines of its own.
    private static string Shown(string name) => OneLine(Cut(name, OntologyLimits.MaxNameLength));

    private static string OneLine(string text) =>
        OntologyNames.IsOneLine(text) ? text : string.Concat(text.Select(c => char.IsControl(c) || c is '\u2028' or '\u2029' ? ' ' : c));

    private static string Line(OntologyDocument document, string thing)
    {
        var definition = document.Classes.Find(thing)!;
        var line = new StringBuilder("- ").Append(thing);
        if (definition.Aliases.Count > 0)
        {
            line.Append(" (also ").AppendJoin(", ", definition.Aliases.Select(Alias)).Append(')');
        }

        if (definition.Description is { Length: > 0 } meaning)
        {
            line.Append(": ").Append(meaning.Length > 200 ? meaning[..199] + "…" : meaning.TrimEnd('.'));
        }

        var details = document.SlotNamesOf(thing)
            .Where(detail => document.IsConfirmed(thing, detail) && document.SlotOf(thing, detail) is { } slot && !document.IsLink(slot))
            .Select(detail =>
            {
                var slot = document.SlotOf(thing, detail)!;
                var notes = new List<string>();
                if (slot.Identifier == true)
                {
                    notes.Add("identifier");
                }

                if (slot.Range is { Length: > 0 } range && !document.Classes.ContainsKey(range))
                {
                    notes.Add(range);
                }

                if (OntologySensitivity.Of(detail, slot) == Sensitivity.Confidential)
                {
                    notes.Add("confidential: values masked");
                }

                return detail + Notes(string.Join(", ", notes), slot.Aliases);
            })
            .ToList();
        if (details.Count > 0)
        {
            line.Append(". Details: ").AppendJoin(", ", details);
        }

        // Its column is named only where a confirmed detail reads it: a draft's column stays out.
        if (document.HomeOf(thing) is { Column: { } column } home
            && document.SlotNamesOf(thing).Any(detail => document.IsConfirmed(thing, detail)
                && string.Equals(OntologyNames.ColumnOf(detail, document.SlotOf(thing, detail)!), column, StringComparison.OrdinalIgnoreCase)))
        {
            line.Append(". One per distinct value of ").Append(home.Table).Append('.').Append(column).Append(", in ").Append(home.Source);
        }
        else if (definition.Annotation(OntologyAnnotations.Source) is { } source)
        {
            line.Append(". In ").Append(source);
            if (definition.Annotation(OntologyAnnotations.Table) is { } table)
            {
                line.Append(", ").Append(table);
            }
        }

        return line.Append('.').ToString();
    }

    // " (identifier, integer; also employee number)", or nothing.
    private static string Notes(string notes, IReadOnlyList<string> aliases)
    {
        var also = aliases.Count == 0 ? string.Empty : $"also {string.Join(", ", aliases.Select(Alias))}";
        return notes.Length == 0 && also.Length == 0 ? string.Empty
            : $" ({notes}{(notes.Length > 0 && also.Length > 0 ? "; " : string.Empty)}{also})";
    }

    // The confirmed links whose both ends are in the pack.
    private static List<OntologyPackLink> Links(OntologyDocument document, IReadOnlyList<string> things, bool drafts = false)
    {
        var included = things.ToHashSet(StringComparer.Ordinal);
        return
        [
            .. things.SelectMany(thing => document.SlotNamesOf(thing)
                .Select(detail => (detail, slot: document.SlotOf(thing, detail)))
                .Where(each => each.slot is not null && document.IsLink(each.slot) && included.Contains(each.slot.Range!) && (drafts || document.IsConfirmed(thing, each.detail)))
                .Select(each => new OntologyPackLink(thing, each.detail, each.slot!.Range!, each.slot.Multivalued == true)
                {
                    Title = string.IsNullOrWhiteSpace(each.slot.Title) ? null : Cut(each.slot.Title.Trim(), OntologyLimits.MaxTitleLength),
                    Role = OntologyNames.Same(each.detail, each.slot.Range!) ? null : OntologyNames.Words(each.detail),
                })),
        ];
    }

    // "- Each Employee reports to → one Employee, the Manager (match an Employee's MgrID with the Manager's EmpID)". A
    // link nobody worded keeps its short form, with its name.
    private static string LinkLine(OntologyDocument document, OntologyPackLink link)
    {
        var role = link.Title is not null && link.Role is { } far ? $", the {far}" : string.Empty;
        return $"- Each {link.From} {link.Wording}{Notes(string.Empty, document.SlotOf(link.From, link.Name)!.Aliases)} → {(link.Many ? "many" : "one")} {link.To}{role}{JoinHint(document, link)}";
    }

    // How rows of two things match: the link's column against the target's identifier, when both are known.
    private static string JoinHint(OntologyDocument document, OntologyPackLink link)
    {
        var column = document.SlotOf(link.From, link.Name)?.Annotation(OntologyAnnotations.Column) ?? link.Name;
        var identifier = document.SlotNamesOf(link.To).FirstOrDefault(detail => document.SlotOf(link.To, detail)?.Identifier == true && document.IsConfirmed(link.To, detail));
        if (identifier is null)
        {
            return string.Empty;
        }

        // Employee.MgrID with Employee.EmpID reads as one row, so a worded link to the same thing says whose each is.
        var key = OntologyNames.ColumnOf(identifier, document.SlotOf(link.To, identifier)!);
        return link.Title is not null && link.From == link.To
            ? $" (match {(link.From is [var first, ..] && "AEIOU".Contains(char.ToUpperInvariant(first), StringComparison.Ordinal) ? "an" : "a")} {link.From}'s {column} with the {link.Role ?? link.To}'s {key})"
            : $" (match {link.From}.{column} with {link.To}.{key})";
    }

    // The words of a text, lower case, with simple endings dropped, so "Customers" and "customer" or "invoiced" and
    // "Invoice" match; camelCase and snake_case split into words.
    private static List<string> Stems(string text)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        void Flush()
        {
            if (word.Length > 0)
            {
                words.Add(Stem(word.ToString().ToLowerInvariant()));
                word.Clear();
            }
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (!char.IsLetterOrDigit(c))
            {
                Flush();
                continue;
            }

            if (char.IsUpper(c) && i > 0 && char.IsLower(text[i - 1]))
            {
                Flush();
            }

            word.Append(c);
        }

        Flush();
        return words;
    }

    private static string Stem(string word)
    {
        foreach (var ending in (string[])["ing", "ed", "es", "s", "e"])
        {
            if (word.Length - ending.Length >= 3 && word.EndsWith(ending, StringComparison.Ordinal))
            {
                return word[..^ending.Length];
            }
        }

        return word;
    }
}
