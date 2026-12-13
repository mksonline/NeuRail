namespace Flowchemy.Web.Client.Api;

/// <summary>Whether tools can run on this server, for the Tools page's banner (Q14, DEC-033).</summary>
/// <param name="Enabled">Whether the administrator turned tools on (<c>Flowchemy:Tools:Enabled</c>).</param>
/// <param name="NetworkIsolation">Whether the server can keep a tool off the network.</param>
/// <param name="AllowWithoutNetworkIsolation">Whether tools without network permission run anyway where it can't.</param>
/// <param name="IsAdministrator">Whether the caller adds and changes tools.</param>
/// <param name="Python">The detected Python version, or <see langword="null"/>.</param>
/// <param name="PowerShell">The detected PowerShell version, or <see langword="null"/>.</param>
public sealed record ToolsStatusDto(bool Enabled, bool NetworkIsolation, bool AllowWithoutNetworkIsolation, bool IsAdministrator, string? Python, string? PowerShell);
