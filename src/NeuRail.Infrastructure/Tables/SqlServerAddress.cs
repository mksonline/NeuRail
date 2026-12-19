using System.Globalization;
using System.Net;
using System.Net.Sockets;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Network;
using Microsoft.Data.SqlClient;

namespace NeuRail.Infrastructure.Tables;

/// <summary>
/// The server a SQL Server connection string points to, and the one way NeuRail opens it: the host goes through the
/// outbound request guard, the connection goes to an address the guard allowed (the address checked is the address
/// used), and only the server, database, login and encryption settings of the string are used, so no other keyword
/// (a failover partner, Windows sign-in, an attestation URL) can reach another address or send the server's identity.
/// </summary>
/// <param name="Builder">The parsed connection string.</param>
/// <param name="Host">The server's host name or IP address.</param>
/// <param name="Port">The TCP port; 1433 when none is given.</param>
/// <param name="Instance">A named instance, such as <c>SQLEXPRESS</c>; <see langword="null"/> for the default one.</param>
internal sealed record SqlServerAddress(SqlConnectionStringBuilder Builder, string Host, int Port, string? Instance)
{
    /// <summary>The longest a connection attempt waits.</summary>
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Whether the connection is encrypted (the default unless the string turns it off).</summary>
    public bool Encrypted => Builder.Encrypt != SqlConnectionEncryptOption.Optional;

    /// <summary>Reads a connection string.</summary>
    /// <param name="text">The connection string.</param>
    /// <param name="address">The server, when it can be used.</param>
    /// <param name="problem">What is wrong, written for the user, when it can't.</param>
    /// <returns>Whether the connection string can be used.</returns>
    public static bool TryParse(string? text, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out SqlServerAddress? address, [System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out string? problem)
    {
        address = null;
        SqlConnectionStringBuilder builder;
        try
        {
            // Only read here, never connected with: OpenAsync builds the connection from chosen keywords.
            builder = new SqlConnectionStringBuilder { ConnectionString = text ?? string.Empty };
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException or KeyNotFoundException or InvalidOperationException)
        {
            problem = "The connection string can't be read. Write it as Server=host;Database=name;User ID=…;Password=….";
            return false;
        }

        if (!string.IsNullOrEmpty(builder.AttachDBFilename))
        {
            problem = "Don't attach a database file (AttachDBFilename): connect to a database the server already has.";
            return false;
        }

        if (builder.IntegratedSecurity)
        {
            problem = "Sign in with a SQL Server user and password: Windows sign-in (Integrated Security) isn't supported.";
            return false;
        }

        if (!string.IsNullOrEmpty(builder.FailoverPartner))
        {
            problem = "Remove Failover Partner: NeuRail connects only to the server the guard checked.";
            return false;
        }

        if (builder.Authentication is not (SqlAuthenticationMethod.NotSpecified or SqlAuthenticationMethod.SqlPassword))
        {
            problem = "Sign in with a SQL Server user and password: other Authentication methods aren't supported.";
            return false;
        }

        var source = builder.DataSource?.Trim() ?? string.Empty;
        if (source.Length == 0)
        {
            problem = "The connection string needs a server: add Server=host.";
            return false;
        }

        if (source.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase))
        {
            source = source[4..];
        }
        else if (source.Contains(':', StringComparison.Ordinal) && !IPAddress.TryParse(source.Split(',')[0], out _))
        {
            problem = "Connect over TCP: write the server as host, host,port or host\\instance (named pipes and shared memory aren't supported).";
            return false;
        }

        var port = 1433;
        var comma = source.LastIndexOf(',');
        if (comma >= 0)
        {
            if (!int.TryParse(source[(comma + 1)..].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port) || port is < 1 or > 65535)
            {
                problem = "The port after the comma must be a number from 1 to 65535.";
                return false;
            }

            source = source[..comma];
        }

        string? instance = null;
        var slash = source.IndexOf('\\', StringComparison.Ordinal);
        if (slash >= 0)
        {
            instance = source[(slash + 1)..].Trim();
            source = source[..slash];
        }

        var host = source.Trim().Trim('[', ']');
        if (host is "." or "(local)" || host.StartsWith("(localdb)", StringComparison.OrdinalIgnoreCase))
        {
            host = host.StartsWith("(localdb)", StringComparison.OrdinalIgnoreCase) ? string.Empty : "localhost";
        }

        if (host.Length == 0 || Uri.CheckHostName(host) == UriHostNameType.Unknown)
        {
            problem = "The server's name isn't a host name or an IP address (LocalDB isn't supported).";
            return false;
        }

        if (comma < 0 && !string.IsNullOrEmpty(instance))
        {
            // Finding a named instance's port asks the SQL Server Browser over UDP, which the guard can't check.
            problem = "Give the named instance's port, as Server=host,port: NeuRail doesn't ask the SQL Server Browser for it.";
            return false;
        }

        address = new SqlServerAddress(builder, host, port, string.IsNullOrEmpty(instance) ? null : instance);
        problem = null;
        return true;
    }

    /// <summary>Whether the server is this computer or on a private network, judged from the address alone (any other name counts as external).</summary>
    public bool IsLocal(OutboundRequestGuard guard) =>
        guard.IsLocalUrl(new UriBuilder(Uri.UriSchemeHttp, Host, Port).Uri);

    /// <summary>Why the guard refuses the server outright, for an IP address or a metadata host; <see langword="null"/> otherwise (a host name is checked when connecting).</summary>
    public string? CheckLiteral(OutboundRequestGuard guard) =>
        guard.TryCheckUrl(new UriBuilder(Uri.UriSchemeHttps, Host, Port).Uri.ToString(), out _, out var problem) ? null : problem;

    /// <summary>
    /// Opens a connection: checks the host with the guard and connects over TCP to an allowed address, with only the
    /// database, login and encryption settings of the credential's string.
    /// </summary>
    /// <param name="connectionString">The credential's connection string.</param>
    /// <param name="guard">The outbound request guard.</param>
    /// <param name="timeout">The longest the connection may take to open.</param>
    /// <param name="cancellationToken">Cancels the connection.</param>
    /// <returns>The open connection; the caller disposes it.</returns>
    /// <exception cref="WidgetException">The connection string is unusable, the address is blocked, or the server can't be reached or refuses the login.</exception>
    public static async Task<SqlConnection> OpenAsync(string? connectionString, OutboundRequestGuard guard, TimeSpan timeout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(guard);
        if (!TryParse(connectionString, out var address, out var problem))
        {
            throw new WidgetException(problem, "Fix the connection string on the Credentials page.");
        }

        IReadOnlyList<IPAddress> allowed;
        try
        {
            allowed = await guard.ResolveAllowedAsync(address.Host, address.Port, cancellationToken).ConfigureAwait(false);
        }
        catch (OutboundRequestBlockedException exception)
        {
            throw new WidgetException(exception.Message, "Ask whoever runs this NeuRail server to allow the address, or use another server.", exception);
        }
        catch (SocketException exception)
        {
            throw new WidgetException($"Couldn't find the server {address.Host}.", "Check the server's name in the connection string.", exception);
        }

        var target = allowed.FirstOrDefault(ip => ip.AddressFamily == AddressFamily.InterNetwork) ?? allowed[0];
        // Checked again here, at the address actually used: the credential page allows these only for a private server,
        // and a name can resolve elsewhere by now.
        if ((!address.Encrypted || address.Builder.TrustServerCertificate) && !OutboundRequestGuard.IsLocalAddress(target))
        {
            throw new WidgetException(
                $"{address.Host} is at a public address, so NeuRail won't connect without encryption and a certificate check.",
                "Remove Encrypt=False and TrustServerCertificate from the connection string on the Credentials page.");
        }

        // Built from nothing: only these keywords are copied. Read-only intent is left out on purpose, as it would invite
        // the server to route the client to another address.
        var builder = new SqlConnectionStringBuilder
        {
            DataSource = string.Create(CultureInfo.InvariantCulture, $"tcp:{target},{address.Port}"),
            InitialCatalog = address.Builder.InitialCatalog,
            UserID = address.Builder.UserID,
            Password = address.Builder.Password,
            Encrypt = address.Builder.Encrypt,
            TrustServerCertificate = address.Builder.TrustServerCertificate,
            IntegratedSecurity = false,
            PersistSecurityInfo = false,
            ApplicationName = "NeuRail Data Table",
            ConnectTimeout = (int)Math.Clamp(Math.Min(timeout.TotalSeconds, ConnectTimeout.TotalSeconds), 1, 60),
            MultipleActiveResultSets = false,
            Enlist = false,
        };
        if (IPAddress.TryParse(address.Host, out _) is false)
        {
            // The certificate names the host, not the address connected to.
            builder.HostNameInCertificate = address.Host;
        }

        var connection = new SqlConnection(builder.ConnectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            if (RoutedTo(connection) is not null)
            {
                // The server sent the client on to another address (TDS routing, Azure SQL's Redirect policy), which
                // the guard never checked: refused before any query. SqlClient has already logged in there by now, a
                // residual risk recorded in SECURITY.md.
                throw new WidgetException(RedirectRefused, RedirectHint);
            }

            return connection;
        }
        catch (SqlException exception) when (exception.Data.Contains(RoutingDestinationKey))
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw new WidgetException(RedirectRefused, RedirectHint, exception);
        }
        catch (SqlException exception)
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw new WidgetException(
                exception.Number is 18456 or 4060
                    ? $"The SQL Server at {address.Host} refused the login or the database."
                    : $"Couldn't connect to the SQL Server at {address.Host}.",
                "Check the server, the database, the user and the password in the connection string, and that the server accepts TCP connections.",
                exception);
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>The message when the server redirected the connection (owner decision 6, DEC-075).</summary>
    public const string RedirectRefused = "This server redirected the connection. Use the Proxy connection policy (Azure SQL: Connection policy → Proxy).";

    /// <summary>What to do about a redirect.</summary>
    public const string RedirectHint = "NeuRail connects only to the address it checked. Set the server's connection policy to Proxy, then run again.";

    // SqlClient's key in SqlException.Data for a failure while following a redirect.
    private const string RoutingDestinationKey = "RoutingDestination";

    /// <summary>
    /// Where SqlClient followed a TDS routing answer to, or <see langword="null"/> when it connected where it was told.
    /// SqlClient doesn't expose this publicly; a test fails if the internal property goes away in an update.
    /// </summary>
    /// <param name="connection">An open connection.</param>
    /// <returns>The routed server's name, or <see langword="null"/>.</returns>
    internal static string? RoutedTo(SqlConnection connection)
    {
        const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var inner = typeof(SqlConnection).GetProperty("InnerConnection", Flags)?.GetValue(connection);
        return inner?.GetType().GetProperty("RoutingDestination", Flags)?.GetValue(inner) as string is { Length: > 0 } destination ? destination : null;
    }
}
