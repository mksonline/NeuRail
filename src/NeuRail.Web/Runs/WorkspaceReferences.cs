using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NeuRail.Core.Ontology;
using NeuRail.Core.Widgets;
using NeuRail.Engine;
using NeuRail.Infrastructure.ApiKeys;
using NeuRail.Infrastructure.Data;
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
    /// The stamp hashes the saved settings, an assistant's together with its credential's, since the assistant talks
    /// through it. The credential's secret goes in encrypted, and only into the hash.
    /// </remarks>
    public async Task<string?> GetSettingsStampAsync(string editor, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(name);
        if (editor == Editors.Ontology)
        {
            // What it confirms and how it labels columns decide what a read gives.
            return OntologyReference.TryParse(name, out var ontology)
                && await db.Ontologies.AsNoTracking().Where(row => row.Name == ontology!.Name).Select(row => row.Document).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false) is { } document
                ? Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(document)))
                : null;
        }

        var parts = new List<string?>();
        var credentialName = name;
        if (editor == Editors.Assistant)
        {
            var assistant = await db.Assistants.AsNoTracking()
                .FirstOrDefaultAsync(row => row.Name == name, cancellationToken)
                .ConfigureAwait(false);
            if (assistant is null)
            {
                return null;
            }

            parts.AddRange([
                assistant.CredentialName, assistant.Model, assistant.Role, assistant.RoleDials, assistant.SystemPrompt,
                assistant.Temperature?.ToString("R", CultureInfo.InvariantCulture),
                assistant.MaxOutputTokens?.ToString(CultureInfo.InvariantCulture),
            ]);
            credentialName = assistant.CredentialName;
        }
        else if (editor != Editors.Credential)
        {
            return null;
        }

        var credential = await db.Credentials.AsNoTracking()
            .Where(row => row.Name == credentialName)
            .Select(row => new { row.Kind, row.Settings, row.ProtectedSecrets })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (credential is null && editor == Editors.Credential)
        {
            return null;
        }

        parts.AddRange([credential?.Kind, credential?.Settings, credential?.ProtectedSecrets]);
        var text = string.Join('\u001f', parts.Select(part => part ?? "\u0000"));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}
