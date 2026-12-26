using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NeuRail.Core.Ontology;
using NeuRail.Core.Widgets;
using NeuRail.Engine;
using NeuRail.Infrastructure.ApiKeys;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Ontologies;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Runs;

/// <summary>
/// The engine's view of the request's workspace (<see cref="IWorkspaceReferences"/>): its static variables, and its
/// API keys through <see cref="ApiKeyUsage"/>, which checks the key's hosts and limits and audits refusals.
/// </summary>
internal sealed class WorkspaceReferences(NeuRailDbContext db, ApiKeyUsage keys) : IWorkspaceReferences
{
    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<string, string>> GetVariablesAsync(CancellationToken cancellationToken)
    {
        var rows = await db.Variables.AsNoTracking()
            .Where(row => !row.IsRuntime && row.Value != null)
            .Select(row => new { row.Name, row.Value })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows.ToDictionary(row => row.Name, row => row.Value!, StringComparer.OrdinalIgnoreCase);
    }

    /// <inheritdoc/>
    public async Task<ApiKeyGrant> UseApiKeyAsync(ApiKeyUse use, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(use);
        var result = await keys.UseAsync(use.Name, use.TargetHost, $"{use.WidgetType}.{use.Property}", cancellationToken).ConfigureAwait(false);
        return result switch
        {
            { Exists: false } => ApiKeyGrant.Missing(use.Name),
            { Value: { } value } => ApiKeyGrant.Granted(value),
            _ => ApiKeyGrant.Refused(result.Message!, result.Recommendation!),
        };
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The stamp hashes the saved settings. A connection to a model and an assistant both name an assistant (DEC-171):
    /// its provider, address, models and saved setup, together with its credential's hosts and secret, since a changed
    /// key or binding changes what a run can reach. The secret goes in encrypted, and only into the hash. A connection
    /// that names a database hashes that row.
    /// </remarks>
    public async Task<string?> GetSettingsStampAsync(string editor, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(name);
        if (editor == Editors.Ontology)
        {
            return OntologyReference.TryParse(name, out var ontology) ? await OntologyStampAsync(ontology!.Name, cancellationToken).ConfigureAwait(false) : null;
        }

        if (editor is not (Editors.Assistant or Editors.Credential))
        {
            return null;
        }

        var parts = new List<string?>();
        var assistant = await db.Assistants.AsNoTracking()
            .FirstOrDefaultAsync(row => row.Name == name, cancellationToken)
            .ConfigureAwait(false);
        var database = editor == Editors.Credential
            ? await db.Credentials.AsNoTracking()
                .Where(row => row.Name == name)
                .Select(row => new { row.Kind, row.Settings, row.ProtectedSecrets })
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false)
            : null;
        if (assistant is null && database is null)
        {
            return null;
        }

        if (assistant is not null)
        {
            var key = assistant.CredentialName is null
                ? null
                : await db.ApiKeys.AsNoTracking()
                    .Where(row => row.Name == assistant.CredentialName)
                    .Select(row => new { row.Hosts, row.ProtectedValue })
                    .FirstOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);
            parts.AddRange([
                assistant.Provider, assistant.Settings, assistant.Models, assistant.CredentialName, key?.Hosts, key?.ProtectedValue,
                assistant.Model, assistant.Role, assistant.RoleDials, assistant.SystemPrompt,
                assistant.Temperature?.ToString("R", CultureInfo.InvariantCulture),
                assistant.MaxOutputTokens?.ToString(CultureInfo.InvariantCulture),
            ]);
        }

        parts.AddRange([database?.Kind, database?.Settings, database?.ProtectedSecrets]);
        var text = string.Join('\u001f', parts.Select(part => part ?? "\u0000"));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    // What an ontology confirms and how it labels columns decide what a read gives, and so does what people said on its sources.
    private async Task<string?> OntologyStampAsync(string name, CancellationToken cancellationToken)
    {
        var row = await db.Ontologies.AsNoTracking().Where(row => row.Name == name).Select(row => new { row.Document, row.Format }).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            return null;
        }

        var layers = OntologySerializer.Read(row.Document, row.Format).Document is { } document
            ? await WorkspaceOntologies.LayersAsync(db, document, cancellationToken).ConfigureAwait(false)
            : OntologyDocument.Empty;
        var said = layers.Classes.Count == 0 ? string.Empty : "\u001f" + OntologySerializer.Write(layers, OntologyFormat.Json);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(row.Document + said)));
    }
}
