using NeuRail.Core.Ontology;
using NeuRail.Infrastructure.Network;
using NeuRail.Infrastructure.Storage;
using NeuRail.Infrastructure.Tables;
using NeuRail.Infrastructure.Tables.Engines;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary>The built-in database engines without a host, for tests of what an engine says rather than what it opens.</summary>
internal static class Engines
{
    private static readonly IReadOnlyList<IQueryDialect> Dialects = [new SqliteQueryDialect(), new SqlServerQueryDialect()];

    public static DatabaseEngines All { get; } = With(new OutboundRequestGuard(Options.Create(new NetworkOptions()), new FakeHostResolver([])));

    public static DatabaseEngine Sqlite => All.Find("sqlite")!;

    public static DatabaseEngine SqlServer => All.Find("sqlserver")!;

    public static DatabaseEngines With(OutboundRequestGuard guard) => new(
    [
        new SqliteEngine(Dialects, Options.Create(new StorageOptions()), NullLogger<SqliteEngine>.Instance),
        new SqlServerEngine(Dialects, guard, NullLogger<SqlServerEngine>.Instance),
    ]);
}
