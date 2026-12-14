namespace NeuRail.Web.Client.Api;

/// <summary>A change to an API key: its description, and a new value or none to keep the old one. The name can't change.</summary>
/// <param name="Description">The description, at most 200 characters on one line; empty or <see langword="null"/> removes it.</param>
/// <param name="Value">A new secret value (1 to 4000 characters), or <see langword="null"/> to keep the stored one.</param>
/// <param name="Hosts">The hosts the key may go to, one per line or separated by commas (R1.51); none lets it go anywhere.</param>
/// <param name="RequestsPerMinute">The most uses a minute, or no limit.</param>
/// <param name="RequestsPerMonth">The most uses a calendar month (UTC), or no limit.</param>
public sealed record ApiKeyUpdateDto(string? Description, string? Value, string? Hosts = null, int? RequestsPerMinute = null, int? RequestsPerMonth = null)
{
    /// <summary>The change without the value, so that logging the request can never write the secret.</summary>
    /// <returns>The description, and whether the value is replaced.</returns>
    public override string ToString() => $"{nameof(ApiKeyUpdateDto)} {{ Description = {Description}, Value = {(Value is null ? "kept" : "replaced")}{(Hosts is null ? null : $", Hosts = {Hosts}")} }}";
}
