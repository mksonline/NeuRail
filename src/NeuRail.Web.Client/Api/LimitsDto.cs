namespace NeuRail.Web.Client.Api;

/// <summary>The server's limits that the browser checks before sending something (<c>GET /api/v1/limits</c>).</summary>
/// <param name="UploadBytes">The largest file a project accepts, in bytes.</param>
/// <param name="UploadExtensions">The file extensions NeuRail can read, such as <c>.md</c>, lower case with the dot.</param>
public sealed record LimitsDto(long UploadBytes, IReadOnlyList<string> UploadExtensions);
