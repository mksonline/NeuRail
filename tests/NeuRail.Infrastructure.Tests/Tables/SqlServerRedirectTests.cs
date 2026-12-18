using System.Reflection;
using NeuRail.Infrastructure.Tables;
using Microsoft.Data.SqlClient;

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
        using var connection = new SqlConnection("Server=tcp:127.0.0.1,1433");

        Assert.Null(SqlServerAddress.RoutedTo(connection));
    }

    [Fact]
    public void RedirectRefused_SaysToUseTheProxyPolicy()
    {
        Assert.Equal("This server redirected the connection. Use the Proxy connection policy (Azure SQL: Connection policy → Proxy).", SqlServerAddress.RedirectRefused);
    }
}
