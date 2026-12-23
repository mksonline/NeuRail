using System.Net;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Network;
using NeuRail.Infrastructure.Tables;
using NeuRail.Infrastructure.Tables.Engines;
using NeuRail.Infrastructure.Tests.Tables;
using Microsoft.Extensions.Options;

namespace NeuRail.Infrastructure.Tests.Credentials;

/// <summary>The database credential kind (R2.10): SQLite in a store, SQL Server behind the outbound guard, never a model.</summary>
public sealed class DatabaseCredentialKindTests
{
    private static readonly OutboundRequestGuard Guard = new(
        Options.Create(new NetworkOptions { AllowPrivateNetworks = true }),
        new FakeHostResolver(new() { ["metadata.example"] = [IPAddress.Parse("169.254.169.254")], ["db.example"] = [IPAddress.Parse("203.0.113.7")] }));

    private static readonly DatabaseCredentialKind Kind = new(Engines.With(Guard));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Validate_SqliteInAStore_IsFine() =>
        Assert.Empty(Kind.Validate(Values(new() { ["engine"] = "SQLite", ["store"] = "$store:Data", ["path"] = "sub/invoices.sqlite3" })));

    [Theory]
    [InlineData("Data", "invoices.db", "store")]
    [InlineData("$store:Data", "", "path")]
    [InlineData("$store:Data", "invoices.csv", "path")]
    [InlineData("$store:Data", "C:/app/flowchemy.txt", "path")]
    public void Validate_SqliteProblem_NamesTheField(string store, string path, string field) =>
        Assert.Contains(Kind.Validate(Values(new() { ["engine"] = "sqlite", ["store"] = store, ["path"] = path })), problem => problem.Field == field);

    [Theory]
    [InlineData("Server=db.example;Database=Sales;User ID=r;Password=p")]
    [InlineData("Server=tcp:db.example,1433;Database=Sales")]
    [InlineData("Data Source=10.0.0.5\\SQLEXPRESS,1450;Encrypt=False;Database=Sales")]
    [InlineData("Server=192.168.1.20;TrustServerCertificate=True;Database=Sales")]
    [InlineData("Server=localhost,14330;Encrypt=Optional")]
    public void Validate_SqlServer_IsFine(string connectionString) =>
        Assert.Empty(Kind.Validate(Server(connectionString)));

    [Theory]
    [InlineData("", "Enter the SQL Server connection string.")]
    [InlineData("Nonsense", "can't be read")]
    [InlineData("Database=Sales", "needs a server")]
    [InlineData("Server=169.254.169.254;Database=x", "169.254.169.254")]
    [InlineData("Server=db.example;AttachDBFilename=C:\\data\\app.mdf", "AttachDBFilename")]
    [InlineData("Server=np:\\\\host\\pipe\\sql\\query", "Connect over TCP")]
    [InlineData("Server=db.example,99999", "port")]
    [InlineData("Server=(localdb)\\MSSQLLocalDB", "LocalDB")]
    [InlineData("Server=db.example;Encrypt=False;Password=p", "Turn encryption on")]
    [InlineData("Server=db.example;TrustServerCertificate=True;Password=p", "Remove TrustServerCertificate")]
    [InlineData("Server=db.example;Integrated Security=SSPI", "Windows sign-in")]
    [InlineData("Server=db.example;Failover Partner=10.0.0.5,8080", "Failover Partner")]
    [InlineData("Server=db.example;Authentication=Active Directory Integrated", "Authentication")]
    [InlineData("Server=db.example\\SQLEXPRESS", "named instance's port")]
    public void Validate_SqlServerProblem_SaysWhy(string connectionString, string expected)
    {
        var problem = Assert.Single(Kind.Validate(Server(connectionString)));

        Assert.Equal(SqlServerEngine.ConnectionStringField, problem.Field);
        Assert.Contains(expected, problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_UnknownEngine_NamesTheEngineField() =>
        Assert.Equal("engine", Assert.Single(Kind.Validate(Values(new() { ["engine"] = "oracle" }))).Field);

    [Theory]
    [InlineData("sqlite", null, true)]
    [InlineData("sqlserver", "Server=localhost;Database=x", true)]
    [InlineData("sqlserver", "Server=192.168.1.20,1433;Database=x", true)]
    [InlineData("sqlserver", "Server=db.example;Database=x", false)]
    [InlineData("sqlserver", "nonsense", false)]
    public void IsLocal_ByEngineAndAddress(string engine, string? connectionString, bool local) =>
        Assert.Equal(local, Kind.IsLocal(new CredentialValues(
            new Dictionary<string, string> { ["engine"] = engine },
            connectionString is null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["connectionString"] = connectionString })));

    [Fact]
    public void CreateChatClient_Refuses() =>
        Assert.Contains("can't talk to a model", Assert.Throws<WidgetException>(() => Kind.CreateChatClient(CredentialValues.Empty)).Message, StringComparison.Ordinal);

    [Fact]
    public async Task TestAsync_Sqlite_PassesWithoutOpening() =>
        Assert.True((await Kind.TestAsync(Values(new() { ["engine"] = "sqlite" }), Token)).Succeeded);

    [Fact]
    public async Task TestAsync_SqlServerNotListening_FailsWithTheHostOnly()
    {
        // A port on this computer that nothing listens on: the connection is refused at once.
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        var result = await Kind.TestAsync(Server($"Server=127.0.0.1,{port};Database=x;User ID=u;Password=secret-pw;Encrypt=False;Connect Timeout=2"), Token);

        Assert.False(result.Succeeded);
        Assert.Contains("127.0.0.1", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-pw", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TestAsync_SqlServerAtABlockedAddress_FailsWithoutConnecting()
    {
        var result = await Kind.TestAsync(Server("Server=metadata.example;Database=x"), Token);

        Assert.False(result.Succeeded);
        Assert.Contains("metadata.example", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SqlServerAddress_NamedInstanceAndPort_AreRead()
    {
        Assert.True(SqlServerAddress.TryParse("Server=tcp:db.example,1500", out var withPort, out _));
        Assert.True(SqlServerAddress.TryParse("Server=.\\SQLEXPRESS,1450", out var instance, out _));

        Assert.Equal(("db.example", 1500, (string?)null), (withPort.Host, withPort.Port, withPort.Instance));
        Assert.Equal(("localhost", 1450, (string?)"SQLEXPRESS"), (instance.Host, instance.Port, instance.Instance));
    }

    private static CredentialValues Values(Dictionary<string, string> settings) => new(settings, new Dictionary<string, string>());

    private static CredentialValues Server(string connectionString) => new(
        new Dictionary<string, string> { ["engine"] = "sqlserver" },
        new Dictionary<string, string> { ["connectionString"] = connectionString });
}
