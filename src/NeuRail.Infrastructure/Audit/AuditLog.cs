using System.Text.Json;
using NeuRail.Infrastructure.Data;

namespace NeuRail.Infrastructure.Audit;

/// <summary>Records security-relevant events in the <c>AuditEvents</c> table.</summary>
/// <param name="db">The request's database.</param>
/// <param name="timeProvider">The clock for event times.</param>
public sealed class AuditLog(NeuRailDbContext db, TimeProvider timeProvider)
{
    /// <summary>
    /// Records an event. It saves the request's database, so the event commits together with any change it describes
    /// that is still pending, such as a new credential. Subjects come from user input, so they are cut to
    /// <see cref="AuditEvent.MaxSubjectLength"/> characters.
    /// </summary>
    /// <param name="entry">The event.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task that completes when the event is saved.</returns>
    public async Task WriteAsync(AuditEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        db.AuditEvents.Add(new AuditEvent
        {
            OccurredAt = timeProvider.GetUtcNow().UtcDateTime,
            Type = entry.Type,
            UserId = entry.UserId,
            WorkspaceId = entry.WorkspaceId,
            Subject = entry.Subject is { Length: > AuditEvent.MaxSubjectLength } subject ? subject[..AuditEvent.MaxSubjectLength] : entry.Subject,
            IpAddress = entry.IpAddress,
            Details = DetailsOf(entry),
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    // Cut JSON wouldn't parse, so details that are too long are dropped whole; the event itself is still recorded.
    private static string? DetailsOf(AuditEntry entry) =>
        entry.Details is { Count: > 0 } details && JsonSerializer.Serialize(details, JsonSerializerOptions.Web) is { Length: <= AuditEvent.MaxDetailsLength } json
            ? json
            : null;
}
