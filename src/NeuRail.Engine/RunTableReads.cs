using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;

namespace NeuRail.Engine;

/// <summary>
/// The table reads one run shares (R10.18, DEC-175): a read that asks for it (<see cref="DataTableQuery.ShareInRun"/>)
/// reaches its source once in a run, and every later step that asks the same gets the same rows. So a Conversation, a
/// Chart and a Spreadsheet on one Hub can't disagree because the data changed between their steps. Nothing is kept
/// after the run, and a read that failed is not kept at all. What a run holds is limited (<see cref="MaxReads"/>,
/// <see cref="MaxCells"/>): past it a read reaches its source every time, as an unshared one does.
/// </summary>
internal sealed class RunTableReads
{
    /// <summary>The most reads a run holds: a loop that reads another file each time doesn't fill the memory.</summary>
    public const int MaxReads = 64;

    /// <summary>The most cells (rows times columns) the held reads have together.</summary>
    public const long MaxCells = 5_000_000;

    private readonly ConcurrentDictionary<string, Entry> _reads = new(StringComparer.Ordinal);
    private long _cells;

    /// <summary>How many cells the held reads have.</summary>
    public long Cells => Interlocked.Read(ref _cells);

    /// <summary>How many reads are held.</summary>
    public int Count => _reads.Count;

    /// <summary>Gives the rows of a read made earlier in the run, or reads them now and keeps them.</summary>
    /// <param name="query">What to read. Its <see cref="DataTableQuery.Report"/> is told of what the read left out, also when the rows come from an earlier read.</param>
    /// <param name="read">Reads from the source, with the query it is given.</param>
    /// <param name="stamp">
    /// What the rows' labels depend on besides the query, such as a file's tags when the read starts; rows kept under
    /// another stamp are read again. <see langword="null"/> when nothing does.
    /// </param>
    /// <param name="cancellationToken">
    /// Cancels this caller's wait; the read itself is cancelled by whoever started it, and a caller that was only
    /// waiting then reads for itself.
    /// </param>
    /// <returns>The rows.</returns>
    public async Task<Table> GetAsync(DataTableQuery query, Func<DataTableQuery, Task<Table>> read, string? stamp, CancellationToken cancellationToken)
    {
        var key = KeyOf(query);
        if (!_reads.ContainsKey(key) && (_reads.Count >= MaxReads || Cells >= MaxCells))
        {
            // Full: this read is the caller's own.
            return await read(query).ConfigureAwait(false);
        }

        while (true)
        {
            var made = new Entry(stamp);

            // An async start, so a read that throws at once is a failed task like any other. A read that fails or is
            // cancelled takes itself out, whether or not anybody still waits for it.
            made.Read = new Lazy<Task<Table>>(async () =>
            {
                try
                {
                    var table = await read(query with { Report = made.Report(query.Report) }).ConfigureAwait(false);
                    made.Cells = (long)table.Rows.Count * table.Columns.Count;
                    Interlocked.Add(ref _cells, made.Cells);
                    return table;
                }
                catch
                {
                    _reads.TryRemove(KeyValuePair.Create(key, made));
                    throw;
                }
            });
            var entry = _reads.AddOrUpdate(key, made, (_, held) => held.Stamp == stamp ? held : Replaced(held, made));
            try
            {
                var table = await entry.Read.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
                if (!ReferenceEquals(entry, made))
                {
                    // The step that read was told as the read went on; this one is told now.
                    entry.Replay(query.Report);
                }

                return table;
            }
            catch (OperationCanceledException) when (!ReferenceEquals(entry, made) && entry.Read.Value.IsCanceled && !cancellationToken.IsCancellationRequested)
            {
                // The step that was reading stopped (its time ran out), not this one: this one reads for itself.
                _reads.TryRemove(KeyValuePair.Create(key, entry));
            }
        }
    }

    // Rows read under another stamp are let go for the new ones.
    private Entry Replaced(Entry held, Entry made)
    {
        Interlocked.Add(ref _cells, -Interlocked.Exchange(ref held.Cells, 0));
        return made;
    }

    /// <summary>Forgets a read, so the next one reaches the source.</summary>
    /// <param name="query">The read.</param>
    public void Forget(DataTableQuery query)
    {
        if (_reads.TryRemove(KeyOf(query), out var held))
        {
            Interlocked.Add(ref _cells, -Interlocked.Exchange(ref held.Cells, 0));
        }
    }

    // One read: its rows, what its labels were made under, and what it said it left out.
    private sealed class Entry(string? stamp)
    {
        private readonly List<ValidationIssue> _issues = [];

        public long Cells;

        public string? Stamp => stamp;

        public Lazy<Task<Table>> Read { get; set; } = null!;

        public Action<ValidationIssue> Report(Action<ValidationIssue>? first) => issue =>
        {
            lock (_issues)
            {
                _issues.Add(issue);
            }

            first?.Invoke(issue);
        };

        public void Replay(Action<ValidationIssue>? report)
        {
            if (report is null)
            {
                return;
            }

            ValidationIssue[] said;
            lock (_issues)
            {
                said = [.. _issues];
            }

            foreach (var issue in said)
            {
                report(issue);
            }
        }
    }

    /// <summary>
    /// What makes two reads the same: everything that decides the rows and their labels. The time limit and who is
    /// told of what a read left out don't.
    /// </summary>
    /// <param name="query">The read.</param>
    /// <returns>The key.</returns>
    internal static string KeyOf(DataTableQuery query)
    {
        var key = new StringBuilder();
        void Add(string? part) => key.Append(part is null ? "-" : string.Create(CultureInfo.InvariantCulture, $"{part.Length}:{part}")).Append('|');
        Add(query.Connection.IsEmpty ? null : query.Connection.Name);
        Add(query.Store);
        Add(query.Path);
        Add(query.Sheet);
        Add(query.Table);
        Add(query.Sql);
        Add(query.MaxRows.ToString(CultureInfo.InvariantCulture));
        Add(query.Name);
        Add(query.Ontology);
        Add(query.Thing);
        Add(query.Floor?.ToString());
        Add(query.TagByHints ? "hints" : null);
        foreach (var (name, value) in query.Parameters.OrderBy(parameter => parameter.Key, StringComparer.Ordinal))
        {
            Add(name);
            Add(value?.GetType().Name);
            Add(Convert.ToString(value, CultureInfo.InvariantCulture));
        }

        return key.ToString();
    }
}

/// <summary>A table source whose shared reads come from the run's <see cref="RunTableReads"/>; every other read goes on as it is.</summary>
internal sealed class SharedDataTableSource(IDataTableSource inner, RunTableReads shared) : IDataTableSource
{
    /// <inheritdoc />
    public Task<Table> ReadAsync(DataTableQuery query, CancellationToken cancellationToken) => ReadAsync(query, null, cancellationToken);

    /// <summary>Reads, or gives the rows the run holds when they were read under the same stamp.</summary>
    /// <param name="query">The read.</param>
    /// <param name="stamp">What the rows' labels depend on besides the query: a file's tags when the read starts.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The rows.</returns>
    public Task<Table> ReadAsync(DataTableQuery query, string? stamp, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        return query.ShareInRun ? shared.GetAsync(query, asked => inner.ReadAsync(asked, cancellationToken), stamp, cancellationToken) : inner.ReadAsync(query, cancellationToken);
    }

    /// <summary>Reads again from the source, in place of the rows the run holds.</summary>
    /// <param name="query">The read.</param>
    /// <param name="stamp">The stamp the new rows are kept under.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The rows.</returns>
    public Task<Table> RefreshAsync(DataTableQuery query, string? stamp, CancellationToken cancellationToken)
    {
        shared.Forget(query);
        return ReadAsync(query, stamp, cancellationToken);
    }
}
