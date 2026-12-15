namespace NeuRail.Infrastructure.Audit;

/// <summary>An event to record in the audit log. Never put a secret in it.</summary>
/// <param name="Type">What happened, one of the <see cref="AuditEventTypes"/>.</param>
/// <param name="UserId">The user involved, if known.</param>
/// <param name="WorkspaceId">The workspace involved, if any.</param>
/// <param name="Subject">What it happened to, such as a credential name or a sign-in email.</param>
/// <param name="IpAddress">The client address of the request, if known.</param>
public sealed record AuditEntry(string Type, string? UserId = null, Guid? WorkspaceId = null, string? Subject = null, string? IpAddress = null);
