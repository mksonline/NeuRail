using System.Net;
using System.Reflection;
using NeuRail.Infrastructure.Tables;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Network;

namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary>
/// TDS redirects are refused (owner decision 6, DEC-075): a server that sends the client to another address would reach
/// an address the outbound guard never checked. SqlClient follows the redirect itself, so NeuRail reads where it went
/// from SqlClient's internals; these tests fail if an update moves them.
/// </summary>
public sealed class SqlServerRedirectTests
{
    [Fact]
    public void RoutingDestination_InThisSqlClient_IsWhereNeuRailReadsIt()
    {
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        Assert.NotNull(typeof(SqlConnection).GetProperty("InnerConnection", Flags));
        var internalConnection = typeof(SqlConnection).Assembly.GetTypes().Where(type => type.GetProperty("RoutingDestination", Flags) is { PropertyType: var t } && t == typeof(string));
        Assert.NotEmpty(internalConnection);
        Assert.Equal("RoutingDestination", typeof(SqlException).GetField("RoutingDestinationKey", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(null));
    }

    [Fact]
    public void RoutedTo_ConnectionThatNeverOpened_IsNull()
    {
        using var connection = new SqlConnection("Server=tcp:127.0.0.1,1433;Encrypt=True");

        Assert.Null(SqlServerAddress.RoutedTo(connection));
    }

    [Fact]
    public void RedirectRefused_SaysToUseTheProxyPolicy()
    {
        Assert.Equal("This server redirected the connection. Use the Proxy connection policy (Azure SQL: Connection policy → Proxy).", SqlServerAddress.RedirectRefused);
    }

    // A name the credential page saw as private can resolve to a public address later: weak settings are refused there,
    // before any connection.
    [Theory]
    [InlineData("Server=db.example,1433;Database=x;User ID=u;Password=p;Encrypt=False")]
    [InlineData("Server=db.example,1433;Database=x;User ID=u;Password=p;TrustServerCertificate=True")]
    public async Task OpenAsync_WeakEncryptionToAPublicAddress_IsRefusedBeforeConnecting(string connectionString)
    {
        var guard = new OutboundRequestGuard(Options.Create(new NetworkOptions()), new FakeHostResolver(new() { ["db.example"] = [IPAddress.Parse("203.0.113.7")] }));

        var refused = await Assert.ThrowsAsync<WidgetException>(() => SqlServerAddress.OpenAsync(connectionString, guard, TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken));

        Assert.Contains("public address", refused.Message, StringComparison.Ordinal);
    }
}
