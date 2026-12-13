using System.Globalization;
using Flowchemy.Infrastructure.Audit;
using Flowchemy.Infrastructure.Data;
using Flowchemy.Infrastructure.Vaults;
using Microsoft.EntityFrameworkCore;

namespace Flowchemy.Infrastructure.ApiKeys;

/// <summary>
/// Hands out API key values for runs (R1.51, DEC-047): only for a host the key is bound to (a key without hosts goes
/// nowhere), and within its limits per
/// minute and per calendar month (UTC), counted in one conditional update so parallel runs can't go past a limit. Every
/// refusal is audited with the key's name, the widget and the host, never the value.
/// </summary>
public sealed class ApiKeyUsage(FlowchemyDbContext db, ApiKeyVault vault, AuditLog audit, TimeProvider time)
{
    /// <summary>Asks for a key's value for one use.</summary>
    /// <param name="name">The key's name, ignoring case.</param>
    /// <param name="host">The host the value goes to, or <see langword="null"/> when the property names none.</param>
    /// <param name="use">What uses it, for the audit log, such as <c>flowchemy.http-request.authorization</c>.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The value, or the refusal.</returns>
    public async Task<ApiKeyUseResult> UseAsync(string name, string? host, string use, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(use);
        var key = await db.ApiKeys.AsNoTracking().FirstOrDefaultAsync(row => row.Name == name, cancellationToken).ConfigureAwait(false);
        if (key is null)
        {
            return ApiKeyUseResult.Missing;
        }

        var hosts = ApiKeyHosts.Read(key.Hosts);
        if (hosts.Count == 0)
        {
            await RefuseAsync(key, use, host, "no-hosts", cancellationToken).ConfigureAwait(false);
            return ApiKeyUseResult.Refused(
                $"the key {key.Name} isn't bound to any host, so Flowchemy doesn't know where it may go.",
                $"Add the hosts the key may go to{(host is null ? string.Empty : $", such as {host},")} on the API Keys page.");
        }

        if (!ApiKeyHosts.Allows(hosts, host))
        {
            await RefuseAsync(key, use, host, "host", cancellationToken).ConfigureAwait(false);
            return host is null
                ? ApiKeyUseResult.Refused(
                    $"the key {key.Name} is bound to {string.Join(", ", hosts)}, and this property doesn't say which host it sends to.",
                    "Use the key in a property that names its host, such as HTTP Request's Authorization.")
                : ApiKeyUseResult.Refused(
                    $"the key {key.Name} may only go to {string.Join(", ", hosts)}, not to {host}.",
                    $"Use a key bound to {host}, or add {host} to the key's hosts on the API Keys page.");
        }

        return await CountAsync(key, use, host, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Asks for a key's value for a tool's environment variable (R1.37). A tool is a program, so Flowchemy can't see
    /// where it sends the value: the key still needs hosts (a key without hosts goes nowhere), its limits still count,
    /// and the administrator who declared the variable on the tool decided the rest. Refusals are audited.
    /// </summary>
    /// <param name="name">The key's name, ignoring case.</param>
    /// <param name="use">What uses it, for the audit log, such as <c>tool Summarize.OPENAI_KEY</c>.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The value, or the refusal.</returns>
    public async Task<ApiKeyUseResult> UseForToolAsync(string name, string use, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(use);
        var key = await db.ApiKeys.AsNoTracking().FirstOrDefaultAsync(row => row.Name == name, cancellationToken).ConfigureAwait(false);
        if (key is null)
        {
            return ApiKeyUseResult.Missing;
        }

        if (ApiKeyHosts.Read(key.Hosts).Count == 0)
        {
            await RefuseAsync(key, use, null, "no-hosts", cancellationToken).ConfigureAwait(false);
            return ApiKeyUseResult.Refused(
                $"the key {key.Name} isn't bound to any host, so Flowchemy doesn't know where it may go.",
                "Add the hosts the key may go to on the API Keys page.");
        }

        return await CountAsync(key, use, null, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ApiKeyUseResult> CountAsync(ApiKey key, string use, string? host, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var minute = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, DateTimeKind.Utc);
        var month = now.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        var counted = await db.ApiKeys
            .Where(row => row.Id == key.Id
                && (row.RequestsPerMinute == null || row.MinuteStart != minute || row.MinuteUses < row.RequestsPerMinute)
                && (row.RequestsPerMonth == null || row.Month != month || row.MonthUses < row.RequestsPerMonth))
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.MinuteUses, row => row.MinuteStart == minute ? row.MinuteUses + 1 : 1)
                    .SetProperty(row => row.MinuteStart, minute)
                    .SetProperty(row => row.MonthUses, row => row.Month == month ? row.MonthUses + 1 : 1)
                    .SetProperty(row => row.Month, month),
                cancellationToken)
            .ConfigureAwait(false);
        if (counted == 0)
        {
            var current = await db.ApiKeys.AsNoTracking().FirstAsync(row => row.Id == key.Id, cancellationToken).ConfigureAwait(false);
            var perMinute = current.RequestsPerMinute is { } minuteLimit && current.MinuteStart == minute && current.MinuteUses >= minuteLimit;
            await RefuseAsync(key, use, host, perMinute ? "minute-limit" : "month-limit", cancellationToken).ConfigureAwait(false);
            return perMinute
                ? ApiKeyUseResult.Refused(
                    $"the key {key.Name} reached its limit of {current.RequestsPerMinute} uses a minute.",
                    "Wait a minute and run again, or raise the limit on the API Keys page.")
                : ApiKeyUseResult.Refused(
                    $"the key {key.Name} reached its limit of {current.RequestsPerMonth} uses this month.",
                    "Raise the limit on the API Keys page, or wait for next month.");
        }

        return ApiKeyUseResult.Granted(vault.Unprotect(key.ProtectedValue));
    }

    private Task RefuseAsync(ApiKey key, string use, string? host, string reason, CancellationToken cancellationToken) =>
        audit.WriteAsync(new AuditEntry(AuditEventTypes.ApiKeyRefused, WorkspaceId: key.WorkspaceId, Subject: $"{key.Name} for {use} to {host ?? "no host"}: {reason}"), cancellationToken);
}

/// <summary>The answer of <see cref="ApiKeyUsage.UseAsync"/>.</summary>
public sealed class ApiKeyUseResult
{
    private ApiKeyUseResult(string? value, bool exists, string? message, string? recommendation)
    {
        Value = value;
        Exists = exists;
        Message = message;
        Recommendation = recommendation;
    }

    /// <summary>The answer for a key that doesn't exist.</summary>
    public static ApiKeyUseResult Missing { get; } = new(null, false, null, null);

    /// <summary>The value, or <see langword="null"/> when refused or missing.</summary>
    public string? Value { get; }

    /// <summary>Whether the key exists.</summary>
    public bool Exists { get; }

    /// <summary>Why it was refused, never the value.</summary>
    public string? Message { get; }

    /// <summary>What to do about the refusal.</summary>
    public string? Recommendation { get; }

    /// <summary>Grants the value.</summary>
    /// <param name="value">The key's value.</param>
    /// <returns>The answer.</returns>
    public static ApiKeyUseResult Granted(string value) => new(value, true, null, null);

    /// <summary>Refuses a key that exists.</summary>
    /// <param name="message">Why.</param>
    /// <param name="recommendation">What to do.</param>
    /// <returns>The answer.</returns>
    public static ApiKeyUseResult Refused(string message, string recommendation) => new(null, true, message, recommendation);

    /// <inheritdoc/>
    public override string ToString() => Value is null ? $"Refused: {Message}" : "Granted"; // never the value
}
