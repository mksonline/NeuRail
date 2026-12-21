namespace NeuRail.Web.Client.Api;

/// <summary>
/// An API key of the workspace (R1.39, Q19), without its value: the value never leaves the server, so the page can only
/// say when it was set.
/// </summary>
/// <param name="Id">The key id.</param>
/// <param name="Name">The name, used in widget properties as <c>$api:Name</c>.</param>
/// <param name="Description">The optional description, not secret.</param>
/// <param name="CreatedAt">When it was created (UTC).</param>
/// <param name="UpdatedAt">When its description or value last changed (UTC).</param>
/// <param name="ValueSetAt">When its value was last set (UTC).</param>
/// <param name="Hosts">The hosts the key may go to, one per line (R1.51); none lets it go anywhere.</param>
/// <param name="RequestsPerMinute">The most uses a minute, or no limit.</param>
/// <param name="RequestsPerMonth">The most uses a calendar month (UTC), or no limit.</param>
/// <param name="UsesThisMonth">The uses counted this month.</param>
public sealed record ApiKeyDto(
    Guid Id,
    string Name,
    string? Description,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    DateTime ValueSetAt,
    string? Hosts = null,
    int? RequestsPerMinute = null,
    int? RequestsPerMonth = null,
    int UsesThisMonth = 0);
