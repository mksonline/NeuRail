namespace NeuRail.Infrastructure.Audit;

/// <summary>An event to record in the audit log. Never put a secret in it, nor the client address (owner decision 2026-12-22).</summary>
/// <param name="Type">What happened, one of the <see cref="AuditEventTypes"/>.</param>
/// <param name="UserId">The user involved, if known.</param>
/// <param name="WorkspaceId">The workspace involved, if any.</param>
/// <param name="Subject">What it happened to, such as a credential name or a sign-in email.</param>
public sealed record AuditEntry(string Type, string? UserId = null, Guid? WorkspaceId = null, string? Subject = null)
{
    /// <summary>
    /// More about the event (R4.10): ids, hashes, counts and statuses, written as a small JSON object. Never a name, a
    /// prompt, a value or file content. Details longer than <see cref="Data.AuditEvent.MaxDetailsLength"/> aren't kept.
    /// </summary>
    public IReadOnlyDictionary<string, object?>? Details { get; init; }
}
