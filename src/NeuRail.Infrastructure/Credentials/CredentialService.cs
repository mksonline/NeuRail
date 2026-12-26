using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using System.Text.Json;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Descriptions;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>
/// The current workspace's credentials: list, create, update, delete and test. It checks input against the kind's
/// fields, keeps secrets write-only and encrypted, and records every change in the audit log in the same save.
/// </summary>
/// <param name="db">The workspace-scoped database.</param>
/// <param name="kinds">The credential kinds.</param>
/// <param name="vault">Encrypts and decrypts secrets.</param>
/// <param name="audit">Records changes.</param>
/// <param name="timeProvider">The clock for change times.</param>
public sealed class CredentialService(
    NeuRailDbContext db, CredentialKindRegistry kinds, CredentialVault vault, AuditLog audit, TimeProvider timeProvider)
{
    /// <summary>The name of the assistant every workspace starts with: the offline Echo model.</summary>
    public const string EchoCredentialName = "Echo";

    /// <summary>The most credentials a workspace may have.</summary>
    public const int MaxPerWorkspace = 100;

    /// <summary>The longest setting or secret value, in characters.</summary>
    public const int MaxValueLength = 4000;

    /// <summary>Lists the workspace's credentials by name.</summary>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The credentials, without secrets.</returns>
    public async Task<IReadOnlyList<CredentialSummary>> ListAsync(CancellationToken cancellationToken)
    {
        var rows = await db.Credentials.AsNoTracking().OrderBy(row => row.Name).ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(Summarize)];
    }

    /// <summary>Gets a credential of the workspace.</summary>
    /// <param name="id">The credential id.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The credential, or <see langword="null"/> when the workspace has none with that id.</returns>
    public async Task<CredentialSummary?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await db.Credentials.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken).ConfigureAwait(false);
        return row is null ? null : Summarize(row);
    }

    /// <summary>Creates a credential.</summary>
    /// <param name="input">What the user entered.</param>
    /// <param name="actor">Who creates it, for the audit log.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <returns>The saved credential, or the problems with the input.</returns>
    public async Task<CredentialResult> CreateAsync(CredentialInput input, AuditActor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(actor);
        if (kinds.Find(input.Kind) is not { } kind)
        {
            return CredentialResult.Invalid([new CredentialProblem("kind", $"There is no credential kind \"{input.Kind}\".")]);
        }

        if (kind.IsAssistant)
        {
            // Since the vault (DEC-171) a model's connection is an assistant, and its key a credential of the vault.
            return CredentialResult.Invalid([new CredentialProblem("kind", $"{kind.Name} is an assistant's provider: add it on the Assistants page, and its key here as a secret.")]);
        }

        var (values, problems) = await CheckAsync(input, kind, [], null, secretsDropped: false, cancellationToken).ConfigureAwait(false);
        if (await db.Credentials.CountAsync(cancellationToken).ConfigureAwait(false) >= MaxPerWorkspace)
        {
            problems.Add(new CredentialProblem("name", $"A workspace may have at most {MaxPerWorkspace} credentials."));
        }

        if (problems.Count > 0)
        {
            return CredentialResult.Invalid(problems);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var row = new Credential { Id = Guid.NewGuid(), Name = input.Name.Trim(), Kind = kind.Id, CreatedAt = now };
        Store(row, values, now);
        db.Credentials.Add(row);

        // What was known of an earlier one by this name isn't known of this one, least of all what may be shown.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await SourceDescriptionStore.RemoveAsync(db, row.Name, cancellationToken).ConfigureAwait(false);
        await audit.WriteAsync(Entry(AuditEventTypes.CredentialCreated, row, actor), cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return CredentialResult.Saved(Summarize(row));
    }

    /// <summary>
    /// Changes a credential. Its kind can't change; secret fields that the input leaves out keep their values, unless a
    /// setting that decides where they are sent (such as the base URL) changes: then the stored secrets are dropped and
    /// must be entered again.
    /// </summary>
    /// <param name="id">The credential id.</param>
    /// <param name="input">What the user entered.</param>
    /// <param name="actor">Who changes it, for the audit log.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <returns>The saved credential or the problems, or <see langword="null"/> when the workspace has no such credential.</returns>
    public async Task<CredentialResult?> UpdateAsync(Guid id, CredentialInput input, AuditActor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(actor);
        var row = await db.Credentials.FirstOrDefaultAsync(row => row.Id == id, cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            return null;
        }

        if (!string.Equals(input.Kind, row.Kind, StringComparison.Ordinal) || kinds.Find(row.Kind) is not { } kind)
        {
            return CredentialResult.Invalid([new CredentialProblem("kind", "A credential's kind can't change; create a new credential instead.")]);
        }

        if (kind.IsAssistant)
        {
            // A row the move couldn't take (its secret can't be read here) can only be deleted.
            return CredentialResult.Invalid([new CredentialProblem("kind", $"{kind.Name} is an assistant's provider: delete this one, then add it on the Assistants page.")]);
        }

        var keepSecrets = SettingsKeepSecrets(kind, CredentialRows.ReadSettings(row), input.Settings);
        var stored = keepSecrets ? StoredSecretsOrNone(row) : [];
        var (values, problems) = await CheckAsync(
            input, kind, stored, id, secretsDropped: !keepSecrets && row.ProtectedSecrets is not null, cancellationToken).ConfigureAwait(false);
        if (problems.Count > 0)
        {
            return CredentialResult.Invalid(problems);
        }

        var before = row.Name;
        row.Name = input.Name.Trim();
        Store(row, values, timeProvider.GetUtcNow().UtcDateTime);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await audit.WriteAsync(Entry(AuditEventTypes.CredentialUpdated, row, actor), cancellationToken).ConfigureAwait(false);
        await SourceDescriptionStore.RenameAsync(db, before, row.Name, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return CredentialResult.Saved(Summarize(row));
    }

    /// <summary>Deletes a credential. Widgets that use it fail with "no credential named …" until they get another one.</summary>
    /// <param name="id">The credential id.</param>
    /// <param name="actor">Who deletes it, for the audit log.</param>
    /// <param name="cancellationToken">Cancels the deletion.</param>
    /// <returns><see langword="false"/> when the workspace has no such credential.</returns>
    public async Task<bool> DeleteAsync(Guid id, AuditActor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var row = await db.Credentials.FirstOrDefaultAsync(row => row.Id == id, cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            return false;
        }

        db.Credentials.Remove(row);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await audit.WriteAsync(Entry(AuditEventTypes.CredentialDeleted, row, actor), cancellationToken).ConfigureAwait(false);
        await SourceDescriptionStore.RemoveAsync(db, row.Name, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Checks that a credential's server answers (the Test button).</summary>
    /// <param name="id">The credential id.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>The outcome, or <see langword="null"/> when the workspace has no such credential.</returns>
    public async Task<CredentialTestResult?> TestAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await db.Credentials.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            return null;
        }

        try
        {
            var (kind, values) = CredentialRows.Open(row, kinds, vault);
            return await kind.TestAsync(values, cancellationToken).ConfigureAwait(false);
        }
        catch (WidgetException exception)
        {
            return CredentialTestResult.Failed(exception.Message, exception.Recommendation ?? string.Empty);
        }
    }

    private async Task<(CredentialValues Values, List<CredentialProblem> Problems)> CheckAsync(
        CredentialInput input, ICredentialKind kind, Dictionary<string, string> storedSecrets, Guid? id, bool secretsDropped,
        CancellationToken cancellationToken)
    {
        var problems = new List<CredentialProblem>();
        var name = input.Name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > Credential.MaxNameLength)
        {
            problems.Add(new CredentialProblem("name", $"Enter a name of 1 to {Credential.MaxNameLength} characters."));
        }
        else
        {
            // Also a name that only looks another one (HR² and HR2): what is known of a source is found by a looser key.
            var all = await db.Credentials.Select(row => new { row.Id, row.Name }).ToListAsync(cancellationToken).ConfigureAwait(false);
            var isNew = !all.Exists(row => row.Id == id && row.Name == name);
            if (isNew && ReferenceSyntax.FindAny(name) is not null)
            {
                // What is known of a source is kept by its name, and a store's is its reference.
                problems.Add(new CredentialProblem("name", "A name can't hold a reference such as $store:Data. Pick another one."));
            }
            else if (all.Exists(row => row.Id != id
                && (string.Equals(row.Name, name, StringComparison.OrdinalIgnoreCase) || (isNew && OntologyTableKey.SourceOf(row.Name) == OntologyTableKey.SourceOf(name)))))
            {
                problems.Add(new CredentialProblem("name", $"A credential named \"{name}\" already exists."));
            }
        }

        var settings = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (field, value) in input.Settings)
        {
            if (!kind.Fields.Any(candidate => candidate.Id == field && !candidate.Secret))
            {
                problems.Add(new CredentialProblem(field, $"{kind.Name} has no setting \"{field}\"."));
            }
            else if (value?.Length > MaxValueLength)
            {
                problems.Add(new CredentialProblem(field, $"Enter at most {MaxValueLength} characters."));
            }
            else if (!string.IsNullOrWhiteSpace(value))
            {
                settings[field] = value.Trim();
            }
        }

        var secrets = new Dictionary<string, string>(storedSecrets, StringComparer.Ordinal);
        foreach (var (field, value) in input.Secrets)
        {
            if (!kind.Fields.Any(candidate => candidate.Id == field && candidate.Secret))
            {
                problems.Add(new CredentialProblem(field, $"{kind.Name} has no secret \"{field}\"."));
            }
            else if (value?.Length > MaxValueLength)
            {
                problems.Add(new CredentialProblem(field, $"Enter at most {MaxValueLength} characters."));
            }
            else if (string.IsNullOrEmpty(value))
            {
                secrets.Remove(field);
            }
            else
            {
                secrets[field] = value;
            }
        }

        foreach (var field in kind.Fields.Where(field => field.Required && !(field.Secret ? secrets : settings).ContainsKey(field.Id)))
        {
            problems.Add(new CredentialProblem(field.Id, field.Secret && secretsDropped
                ? $"Enter \"{field.Label}\" again: a setting that decides where it is sent changed, and a stored secret is never sent to a new address."
                : $"\"{field.Label}\" is required."));
        }

        var values = new CredentialValues(settings, secrets);
        if (problems.Count == 0)
        {
            problems.AddRange(kind.Validate(values));
        }

        return (values, problems);
    }

    // Whether an edit leaves every setting that decides where secrets are sent as it was. Settings compare as they
    // are stored: trimmed, with empty meaning none.
    private static bool SettingsKeepSecrets(
        ICredentialKind kind, IReadOnlyDictionary<string, string> storedSettings, IReadOnlyDictionary<string, string?> newSettings)
    {
        foreach (var field in kind.Fields.Where(field => !field.Secret && !field.KeepsSecretsOnChange))
        {
            var before = storedSettings.TryGetValue(field.Id, out var old) ? old : string.Empty;
            var after = newSettings.TryGetValue(field.Id, out var value) ? value?.Trim() ?? string.Empty : string.Empty;
            if (!string.Equals(before, after, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    // On update, unreadable stored secrets (for example after the key ring changed) count as none, so the user can
    // fix the credential by entering them again.
    private Dictionary<string, string> StoredSecretsOrNone(Credential row)
    {
        try
        {
            return CredentialRows.ReadSecrets(row, vault);
        }
        catch (WidgetException)
        {
            return [];
        }
    }

    private void Store(Credential row, CredentialValues values, DateTime now)
    {
        row.Settings = JsonSerializer.Serialize(values.Settings);
        row.ProtectedSecrets = CredentialRows.ProtectSecrets(values.Secrets, vault);
        row.UpdatedAt = now;
    }

    private CredentialSummary Summarize(Credential row)
    {
        var settings = CredentialRows.ReadSettings(row);
        var isLocal = CredentialRows.IsLocal(row, kinds);
        return new CredentialSummary(row.Id, row.Name, row.Kind, settings, row.ProtectedSecrets is not null, isLocal, row.UpdatedAt);
    }

    private AuditEntry Entry(string type, Credential row, AuditActor actor) =>
        new(type, actor.UserId, db.CurrentWorkspaceId, row.Name);
}
