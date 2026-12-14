namespace NeuRail.Infrastructure.Audit;

/// <summary>Who made a change, for the audit log.</summary>
/// <param name="UserId">The signed-in user's id, if any.</param>
/// <param name="IpAddress">The client address of the request, if known.</param>
public sealed record AuditActor(string? UserId, string? IpAddress);
