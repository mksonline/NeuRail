namespace NeuRail.Web.Client.Api;

/// <summary>A credential as the API returns it: never with a secret, only whether one is stored.</summary>
/// <param name="Id">The credential id.</param>
/// <param name="Name">The name widgets use.</param>
/// <param name="Kind">The kind id, for example <c>ollama</c>.</param>
/// <param name="Settings">The non-secret values by field id.</param>
/// <param name="HasSecret">Whether a secret value is stored.</param>
/// <param name="IsLocal">Whether data sent with it stays on the user's machine or network.</param>
/// <param name="UpdatedAt">When it last changed (UTC).</param>
public sealed record CredentialDto(
    Guid Id, string Name, string Kind, IReadOnlyDictionary<string, string> Settings, bool HasSecret, bool IsLocal, DateTime UpdatedAt)
{
    /// <summary>The kind id of database credentials (SQLite, SQL Server), which only Data Table reads with.</summary>
    public const string DatabaseKind = "database";

    /// <summary>Whether it opens a database rather than a model server (R1 of M11.2a): model pickers leave it out.</summary>
    public bool IsDatabase => Kind == DatabaseKind;
}
