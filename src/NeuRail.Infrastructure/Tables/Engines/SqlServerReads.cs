using NeuRail.Core.Ontology;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace NeuRail.Infrastructure.Tables.Engines;

/// <summary>
/// The ontology's second wall on SQL Server (DEC-131). SQL Server has no authorizer, so this reads the query as Microsoft's
/// parser understands it: every table must be confirmed, and every column is looked for where the server looks for it,
/// from its own level outward. Every name in the query must have been placed, so a form this class doesn't know is refused
/// and never passed over.
/// </summary>
internal static class SqlServerReads
{
    /// <summary>Finds the first name of a query that isn't confirmed.</summary>
    /// <param name="query">The query, as it is about to run.</param>
    /// <param name="rule">The ontology's rule for this database.</param>
    /// <returns>The table, column or form; <see langword="null"/> when all it reads is confirmed.</returns>
    public static string? FirstUnconfirmed(string query, OntologyQueryRule rule)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(rule);
        using var reader = new StringReader(query);
        var parsed = new TSql170Parser(initialQuotedIdentifiers: true).Parse(reader, out var errors);
        if (errors.Count > 0 || parsed is not TSqlScript { Batches: [{ Statements: [SelectStatement { Into: null } statement] }] })
        {
            return "more than one SELECT";
        }

        var places = new Places(rule);
        statement.Accept(places);
        if (places.Refused is null)
        {
            statement.Accept(new Leftovers(places));
        }

        return places.Refused;
    }

    // One table, CTE or subquery of a FROM: the name it goes by and its columns, a real table's being the confirmed ones.
    private sealed record Source(string? Name, bool IsReal, HashSet<string> Columns);

    // The sources a name can mean at one level, and the level around it. An unsure level may not be seen by the server, so
    // it can refuse a name but not settle it.
    private sealed record Level(IReadOnlyList<Source> Sources, Level? Around, bool IsSure = true);

    // Places every name: tables and CTEs in FROM, columns by level, and the names that read nothing.
    private sealed class Places(OntologyQueryRule rule) : TSqlFragmentVisitor
    {
        // Functions whose first argument is a part of a date, such as day.
        private static readonly HashSet<string> DatePartFirst = new(StringComparer.OrdinalIgnoreCase)
        {
            "DATEADD", "DATEDIFF", "DATEDIFF_BIG", "DATENAME", "DATEPART", "DATETRUNC", "DATE_BUCKET",
        };

        // The functions that work on the values they are given. The others tell of tables, the server or the login, as
        // IDENT_CURRENT('payments') does, so one that isn't here is refused.
        private static readonly HashSet<string> OnValues = new(DatePartFirst, StringComparer.OrdinalIgnoreCase)
        {
            // Aggregates and windows.
            "APPROX_COUNT_DISTINCT", "APPROX_PERCENTILE_CONT", "APPROX_PERCENTILE_DISC", "AVG", "COUNT", "COUNT_BIG", "CUME_DIST", "DENSE_RANK", "FIRST_VALUE", "GROUPING",
            "GROUPING_ID", "LAG", "LAST_VALUE", "LEAD", "MAX", "MIN", "NTILE", "PERCENT_RANK", "PERCENTILE_CONT", "PERCENTILE_DISC", "PRODUCT", "RANK", "ROW_NUMBER", "STDEV",
            "STDEVP", "STRING_AGG", "SUM", "VAR", "VARP",

            // Text.
            "ASCII", "BASE64_DECODE", "BASE64_ENCODE", "CHAR", "CHARINDEX", "CONCAT", "CONCAT_WS", "DATALENGTH", "DIFFERENCE", "EDIT_DISTANCE", "EDIT_DISTANCE_SIMILARITY",
            "FORMAT", "JARO_WINKLER_DISTANCE", "JARO_WINKLER_SIMILARITY", "LEFT", "LEN", "LOWER", "LTRIM", "NCHAR", "PATINDEX", "QUOTENAME", "REGEXP_COUNT", "REGEXP_INSTR",
            "REGEXP_LIKE", "REGEXP_REPLACE", "REGEXP_SUBSTR", "REPLACE", "REPLICATE", "REVERSE", "RIGHT", "RTRIM", "SOUNDEX", "SPACE", "STR", "STRING_ESCAPE", "STUFF",
            "SUBSTRING", "TRANSLATE", "TRIM", "UNICODE", "UNISTR", "UPPER",

            // Numbers and bits.
            "ABS", "ACOS", "ASIN", "ATAN", "ATN2", "BIT_COUNT", "CEILING", "COS", "COT", "DEGREES", "EXP", "FLOOR", "GET_BIT", "LEFT_SHIFT", "LOG", "LOG10", "PI", "POWER",
            "RADIANS", "RAND", "RIGHT_SHIFT", "ROUND", "SET_BIT", "SIGN", "SIN", "SQRT", "SQUARE", "TAN",

            // Dates.
            "CURRENT_TIMEZONE", "CURRENT_TIMEZONE_ID", "DATEFROMPARTS", "DATETIME2FROMPARTS", "DATETIMEFROMPARTS", "DATETIMEOFFSETFROMPARTS", "DAY", "EOMONTH", "GETDATE",
            "GETUTCDATE", "ISDATE", "MONTH", "SMALLDATETIMEFROMPARTS", "SWITCHOFFSET", "SYSDATETIME", "SYSDATETIMEOFFSET", "SYSUTCDATETIME", "TIMEFROMPARTS", "TODATETIMEOFFSET",
            "YEAR",

            // JSON, logic, hashes and IDs.
            "BINARY_CHECKSUM", "CHECKSUM", "CHECKSUM_AGG", "CHOOSE", "COMPRESS", "DECOMPRESS", "GREATEST", "HASHBYTES", "ISJSON", "ISNULL", "ISNUMERIC", "JSON_ARRAY",
            "JSON_ARRAYAGG", "JSON_CONTAINS", "JSON_MODIFY", "JSON_OBJECT", "JSON_OBJECTAGG", "JSON_PATH_EXISTS", "JSON_QUERY", "JSON_VALUE", "LEAST", "NEWID",
        };

        private readonly Dictionary<string, HashSet<string>> _ctes = new(StringComparer.Ordinal);
        private Level? _level;

        public string? Refused { get; private set; }

        public HashSet<Identifier> Placed { get; } = new(ReferenceEqualityComparer.Instance);

        public void Refuse(string what) => Refused ??= what;

        // CTEs come first, each seeing those before it and itself, and no table around it.
        public override void ExplicitVisit(SelectStatement node)
        {
            foreach (var cte in node.WithCtesAndXmlNamespaces?.CommonTableExpressions ?? [])
            {
                Place(cte.ExpressionName);
                var outputs = cte.Columns.Count > 0 ? Named(cte.Columns) : Outputs(cte.QueryExpression);
                if (!_ctes.TryAdd(cte.ExpressionName.Value, outputs))
                {
                    Refuse(cte.ExpressionName.Value);
                }

                cte.QueryExpression.Accept(this);
            }

            node.QueryExpression.Accept(this);
            foreach (var hint in node.OptimizerHints)
            {
                hint.Accept(this);
            }
        }

        public override void ExplicitVisit(QuerySpecification node)
        {
            var around = _level;
            var sources = new List<Source>();
            foreach (var table in node.FromClause?.TableReferences ?? [])
            {
                // Whether APPLY sees the tables before its comma is the server's to say.
                sources.AddRange(Sources(table, sources.Count == 0 ? around : new Level([.. sources], around, IsSure: false)));
            }

            _level = new Level(sources, around);
            node.TopRowFilter?.Accept(this);
            foreach (var element in node.SelectElements)
            {
                element.Accept(this);
            }

            node.WhereClause?.Accept(this);
            node.GroupByClause?.Accept(this);
            node.HavingClause?.Accept(this);
            node.WindowClause?.Accept(this);
            After(node, Outputs(node));
            _level = around;
        }

        // ORDER BY after a UNION stands outside its SELECTs, and takes only the names they give.
        public override void ExplicitVisit(BinaryQueryExpression node)
        {
            node.FirstQueryExpression.Accept(this);
            node.SecondQueryExpression.Accept(this);
            After(node, Outputs(node));
        }

        public override void ExplicitVisit(QueryParenthesisExpression node)
        {
            node.QueryExpression.Accept(this);
            After(node, Outputs(node));
        }

        public override void ExplicitVisit(ColumnReferenceExpression node)
        {
            var parts = node.MultiPartIdentifier?.Identifiers ?? [];
            if (node.ColumnType != ColumnType.Regular || parts.Count is < 1 or > 2)
            {
                Refuse(parts.Count > 0 ? string.Join('.', parts.Select(part => part.Value)) : node.ColumnType == ColumnType.Wildcard ? "*" : node.ColumnType.ToString());
                return;
            }

            if (parts.Count == 1 ? IsConfirmed(parts[0].Value) : IsConfirmed(parts[0].Value, parts[1].Value))
            {
                Place([.. parts, node.Collation]);
            }
            else
            {
                Refuse(string.Join('.', parts.Select(part => part.Value)));
            }
        }

        public override void ExplicitVisit(SelectStarExpression node) => Refuse("*");

        // A call on something, dbo.f(x) or column.value(…), runs code of the database or reads a column that isn't written as one.
        public override void ExplicitVisit(FunctionCall node)
        {
            if (node.CallTarget is not null || !OnValues.Contains(node.FunctionName.Value))
            {
                Refuse(node.CallTarget is MultiPartIdentifierCallTarget { MultiPartIdentifier.Identifiers: var target }
                    ? $"{string.Join('.', target.Select(part => part.Value))}.{node.FunctionName.Value}" : node.FunctionName.Value);
                return;
            }

            // COUNT(*) reads rows, not columns; day in DATEADD(day, …) is a word.
            var name = node.FunctionName.Value;
            Place(node.FunctionName, node.TrimOptions, node.Collation);
            Place([.. node.IgnoreRespectNulls, .. node.AbsentOrNullOnNull]);
            var readsNothing = node.Parameters.FirstOrDefault() switch
            {
                ColumnReferenceExpression { ColumnType: ColumnType.Wildcard } => name.Equals("COUNT", StringComparison.OrdinalIgnoreCase) || name.Equals("COUNT_BIG", StringComparison.OrdinalIgnoreCase),
                IdentifierLiteral => DatePartFirst.Contains(name),
                _ => false,
            };
            foreach (var parameter in node.Parameters.Skip(readsNothing ? 1 : 0))
            {
                parameter.Accept(this);
            }

            foreach (var pair in node.JsonParameters)
            {
                pair.Accept(this);
            }

            node.WithinGroupClause?.Accept(this);
            node.OverClause?.Accept(this);
        }

        // A plan given with the query can pick an index, and BROWSE adds key columns.
        public override void Visit(OptimizerHint node)
        {
            if (node.HintKind == OptimizerHintKind.UsePlan)
            {
                Refuse(nameof(OptimizerHintKind.UsePlan));
            }
        }

        // CURRENT_USER and its kind tell of the login; the time is anyone's.
        public override void Visit(ParameterlessCall node)
        {
            if (node.ParameterlessCallType != ParameterlessCallType.CurrentTimestamp)
            {
                Refuse(node.ParameterlessCallType.ToString());
            }
        }

        public override void Visit(BrowseForClause node) => Refuse(nameof(BrowseForClause));

        public override void Visit(IdentifierLiteral node) => Refuse(node.Value);

        // Names that read nothing: a column's new name, a type, a window, a collation.
        public override void Visit(SelectScalarExpression node) => Place(node.ColumnName?.Identifier);

        public override void Visit(DataTypeReference node) => Place([.. node.Name?.Identifiers ?? []]);

        public override void Visit(OverClause node) => Place(node.WindowName);

        public override void Visit(WindowDefinition node) => Place(node.WindowName, node.RefWindowName);

        public override void Visit(PrimaryExpression node) => Place(node.Collation);

        // The ORDER BY, OFFSET and FOR of a query. An item of ORDER BY that is only a name means the output of that name first.
        private void After(QueryExpression query, HashSet<string> outputs)
        {
            foreach (var item in query.OrderByClause?.OrderByElements ?? [])
            {
                if (item.Expression is ColumnReferenceExpression { ColumnType: ColumnType.Regular, MultiPartIdentifier.Identifiers: [var name] } && outputs.Contains(name.Value))
                {
                    Place(name);
                }
                else
                {
                    item.Accept(this);
                }
            }

            query.OffsetClause?.Accept(this);
            query.ForClause?.Accept(this);
        }

        // The sources of one item of a FROM. ON sees the tables of its own join, and APPLY's right side those of its left.
        private List<Source> Sources(TableReference table, Level? around)
        {
            switch (table)
            {
                case NamedTableReference named:
                    return [Table(named, around)];
                case JoinParenthesisTableReference parenthesis:
                    return Sources(parenthesis.Join, around);
                case QualifiedJoin join:
                    List<Source> both = [.. Sources(join.FirstTableReference, around), .. Sources(join.SecondTableReference, around)];
                    At(new Level(both, around), join.SearchCondition);
                    return both;
                case UnqualifiedJoin join:
                    var left = Sources(join.FirstTableReference, around);
                    var isApply = join.UnqualifiedJoinType is UnqualifiedJoinType.CrossApply or UnqualifiedJoinType.OuterApply;
                    return [.. left, .. Sources(join.SecondTableReference, isApply ? new Level(left, around) : around)];
                case QueryDerivedTable derived:
                    At(around, derived.QueryExpression);
                    Place(derived.Alias);
                    return [new Source(derived.Alias?.Value, false, derived.Columns.Count > 0 ? Named(derived.Columns) : Outputs(derived.QueryExpression))];
                case InlineDerivedTable values:
                    At(around, [.. values.RowValues]);
                    Place(values.Alias);
                    return [new Source(values.Alias?.Value, false, Named(values.Columns))];
                case PivotedTableReference pivot:
                    if (pivot.AggregateFunctionIdentifier.Identifiers is not [var aggregate] || !OnValues.Contains(aggregate.Value))
                    {
                        Refuse(string.Join('.', pivot.AggregateFunctionIdentifier.Identifiers.Select(part => part.Value)));
                    }

                    Place([.. pivot.AggregateFunctionIdentifier.Identifiers, .. pivot.InColumns, pivot.Alias]);
                    return Turned(pivot.TableReference, pivot.Alias, [.. pivot.ValueColumns, pivot.PivotColumn], pivot.InColumns, around);
                case UnpivotedTableReference unpivot:
                    Place(unpivot.PivotColumn, unpivot.ValueColumn, unpivot.Alias);
                    return Turned(unpivot.TableReference, unpivot.Alias, [.. unpivot.InColumns], [unpivot.PivotColumn, unpivot.ValueColumn], around);
                default:
                    Refuse(table.GetType().Name);
                    return [];
            }
        }

        // PIVOT and UNPIVOT of a subquery or CTE: its columns but those it turns, and the new ones. PIVOT groups by every column it isn't told of,
        // so a real table, which may have unconfirmed ones, must be read through a subquery.
        private List<Source> Turned(TableReference table, Identifier? alias, IReadOnlyList<ColumnReferenceExpression> reads, IList<Identifier> gives, Level? around)
        {
            var sources = Sources(table, around);
            if (sources.Exists(source => source.IsReal))
            {
                Refuse("PIVOT");
            }

            At(new Level(sources, around), reads);
            var turned = reads.Select(read => read.MultiPartIdentifier?.Identifiers[^1].Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return [new Source(alias?.Value, false, sources.SelectMany(source => source.Columns).Where(column => !turned.Contains(column)).Concat(gives.Select(column => column.Value)).ToHashSet(StringComparer.Ordinal))];
        }

        // A CTE where it is written exactly as it is defined; a server that tells case apart reads the real table otherwise.
        private Source Table(NamedTableReference table, Level? around)
        {
            var parts = table.SchemaObject.Identifiers;
            var name = string.Join('.', parts.Select(part => part.Value));
            Place([.. parts]);
            Place(table.Alias);
            var goesBy = table.Alias?.Value ?? parts[^1].Value;
            // An index gives its rows in its own order, which tells of a column nobody confirmed; index 0 is the table itself.
            if (table.TableHints.OfType<IndexTableHint>().SelectMany(hint => hint.IndexValues).Any(index => index.ValueExpression is not IntegerLiteral { Value: "0" }))
            {
                Refuse("INDEX");
            }

            if (table.TableHints.OfType<ForceSeekTableHint>().Any(hint => hint.IndexValue is not null))
            {
                Refuse("FORCESEEK");
            }

            if (parts.Count == 1 && _ctes.TryGetValue(name, out var outputs))
            {
                return new Source(goesBy, false, outputs);
            }

            // A dot inside a name would read as a schema.
            if (parts.Count > 2 || parts.Any(part => part.Value.Contains('.', StringComparison.Ordinal)) || rule.ConfirmedColumns(name) is not { } columns)
            {
                Refuse(name);
                return new Source(goesBy, true, []);
            }

            var source = new Source(goesBy, true, columns.ToHashSet(StringComparer.OrdinalIgnoreCase));

            At(around, table.TableSampleClause);
            At(around, table.TemporalClause);
            return source;
        }

        // Visits at another level than the current one.
        private void At(Level? level, params IReadOnlyList<TSqlFragment?> nodes)
        {
            var current = _level;
            _level = level;
            foreach (var node in nodes)
            {
                node?.Accept(this);
            }

            _level = current;
        }

        // A name without a table: the nearest level that gives it. A level with real tables that don't confirm it may still
        // hold it, so the search ends there. With no real table in reach there is nothing to read, and the server says so.
        // Outside every SELECT, as in the ORDER BY of a UNION, no other name has a place.
        private bool IsConfirmed(string column)
        {
            if (_level is null)
            {
                return false;
            }

            for (var level = _level; level is not null; level = level.Around)
            {
                var isGiven = level.Sources.Any(source => !source.IsReal && source.Columns.Contains(column, StringComparer.Ordinal));
                var real = level.Sources.Where(source => source.IsReal).ToList();
                if (!isGiven && real.Count > 0 && !real.Exists(source => source.Columns.Contains(column)))
                {
                    return false;
                }

                if (level.IsSure && (isGiven || real.Count > 0))
                {
                    return true;
                }
            }

            return true;
        }

        // name.column: the nearest table of that name. Written in another case, or without that column, the server may mean one
        // further out, which then must confirm it too. A column no CTE or subquery of that name has is the server's to refuse.
        private bool IsConfirmed(string table, string column)
        {
            var isKnown = false;
            for (var level = _level; level is not null; level = level.Around)
            {
                foreach (var source in level.Sources.Where(source => string.Equals(source.Name, table, StringComparison.OrdinalIgnoreCase)))
                {
                    if (source.IsReal && !source.Columns.Contains(column))
                    {
                        return false;
                    }

                    isKnown = true;
                    if (source.Columns.Contains(column, StringComparer.OrdinalIgnoreCase) && level.IsSure && source.Name == table)
                    {
                        return true;
                    }
                }
            }

            return isKnown;
        }

        // The names a query gives its columns; one without a name can't be read by one.
        private static HashSet<string> Outputs(QueryExpression query) => query switch
        {
            QuerySpecification select => select.SelectElements.OfType<SelectScalarExpression>()
                .Select(element => element.ColumnName?.Value ?? (element.Expression as ColumnReferenceExpression)?.MultiPartIdentifier?.Identifiers[^1].Value)
                .OfType<string>().ToHashSet(StringComparer.Ordinal),
            BinaryQueryExpression both => Outputs(both.FirstQueryExpression),
            QueryParenthesisExpression inner => Outputs(inner.QueryExpression),
            _ => [],
        };

        private HashSet<string> Named(IList<Identifier> columns)
        {
            Place([.. columns]);
            return columns.Select(column => column.Value).ToHashSet(StringComparer.Ordinal);
        }

        private void Place(params IReadOnlyList<Identifier?> names) => Placed.UnionWith(names.OfType<Identifier>());
    }

    // Every name in the query that wasn't placed.
    private sealed class Leftovers(Places places) : TSqlFragmentVisitor
    {
        public override void Visit(Identifier node)
        {
            if (!places.Placed.Contains(node))
            {
                places.Refuse(node.Value);
            }
        }
    }
}
