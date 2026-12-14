namespace NeuRail.Web.Client.Api;

/// <summary>A new API key.</summary>
/// <param name="Name">The name (<see cref="NeuRail.Core.References.ReferenceNames"/>); it can't change later.</param>
/// <param name="Description">An optional description, at most 200 characters on one line.</param>
/// <param name="Value">The secret value, 1 to 4000 characters; line breaks are allowed. It is never sent back.</param>
/// <param name="Hosts">The hosts the key may go to, one per line or separated by commas (R1.51); none lets it go anywhere.</param>
/// <param name="RequestsPerMinute">The most uses a minute, or no limit.</param>
/// <param name="RequestsPerMonth">The most uses a calendar month (UTC), or no limit.</param>
public sealed record ApiKeyCreateDto(string Name, string? Description, string Value, string? Hosts = null, int? RequestsPerMinute = null, int? RequestsPerMonth = null)
{
    /// <summary>The key without its value, so that logging the request can never write the secret.</summary>
    /// <returns>The name and the description.</returns>
    public override string ToString() => $"{nameof(ApiKeyCreateDto)} {{ Name = {Name}, Description = {Description}{(Hosts is null ? null : $", Hosts = {Hosts}")} }}";
}
