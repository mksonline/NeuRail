namespace NeuRail.Infrastructure.Audit;

/// <summary>Who made a change, for the audit log: the user only, never the client address.</summary>
/// <param name="UserId">The signed-in user's id, if any.</param>
public sealed record AuditActor(string? UserId);
