using System.Security.Cryptography;
using System.Text.Json;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.ApiKeys;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Vaults;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>
/// Opens the connection to a model server that a name stands for, in the current workspace: the one place that turns a
/// name into a provider, its values and whether it is local. The chat, embedding and speech clients, the search index
/// and the ontology helper all go through it, so a rule about who may reach a server holds for each of them.
/// <para>
/// The name is an assistant's (DEC-162, DEC-171). Its secret is a credential of the vault, and goes only to a host that
/// credential is bound to (R10.3): the address and the secret are two rows that two people may edit, so the check is
/// made every time a connection opens, not only when either is saved.
/// </para>
/// </summary>
/// <param name="db">The workspace-scoped database.</param>
/// <param name="kinds">The providers.</param>
/// <param name="vault">Decrypts the vault's secrets.</param>
public sealed class ModelConnections(NeuRailDbContext db, CredentialKindRegistry kinds, ApiKeyVault vault)
{
    /// <summary>What to do about a secret that may not go to an assistant's address.</summary>
    public const string BindingAdvice = "On the Credentials page, add the host to the credential, which asks for its secret again; or pick another credential on the assistant.";

    /// <summary>The field a problem with an assistant's credential is reported on.</summary>
    public const string CredentialField = "credential";

    /// <summary>The field a problem with listing an assistant's models is reported on.</summary>
    public const string ModelsField = "models";

    /// <summary>Whether data sent through an assistant stays on this computer or the private network.</summary>
    /// <param name="name">The assistant's name.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns><see langword="null"/> when the workspace has no assistant of that name; no secret is read.</returns>
    public async Task<bool?> IsLocalAsync(string? name, CancellationToken cancellationToken)
    {
        var row = await db.Assistants.AsNoTracking().FirstOrDefaultAsync(row => row.Name == name, cancellationToken).ConfigureAwait(false);
        return row is null ? null : IsLocal(row, kinds);
    }

    /// <summary>What the workspace's assistants are, without opening any: for the checks before a run. No secret is read.</summary>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>Each assistant by name, ignoring case.</returns>
    public async Task<IReadOnlyDictionary<string, AssistantFacts>> ListAsync(CancellationToken cancellationToken)
    {
        var rows = await db.Assistants.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        var facts = new Dictionary<string, AssistantFacts>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            // Two names that differ only in the case of a letter the database tells apart (É and é) are one name here:
            // neither then counts as local or as a known provider, so no check passes on the strength of the other.
            facts[row.Name] = facts.ContainsKey(row.Name)
                ? new AssistantFacts(row.Name, null, false, null, null)
                : new AssistantFacts(row.Name, kinds.Find(row.Provider) is { IsAssistant: true } kind ? kind : null, IsLocal(row, kinds), row.Temperature, row.MaxOutputTokens);
        }

        return facts;
    }

    /// <summary>Opens an assistant's connection: its provider and its values, with the secret of its credential.</summary>
    /// <param name="name">The assistant's name.</param>
    /// <param name="advice">What to do when the workspace has none of that name.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The open connection. It never leaves the server.</returns>
    /// <exception cref="WidgetException">There is no such assistant, or it can't be opened or used.</exception>
    public async Task<ModelConnection> OpenAsync(string? name, string advice, CancellationToken cancellationToken)
    {
        name ??= string.Empty;
        var row = await db.Assistants.AsNoTracking().FirstOrDefaultAsync(row => row.Name == name, cancellationToken).ConfigureAwait(false)
            ?? throw new WidgetException($"This workspace has no assistant named \"{name}\".", advice);
        return await OpenAsync(row, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Opens the connection of an assistant row, saved or about to be.</summary>
    /// <param name="row">The assistant.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The open connection.</returns>
    /// <exception cref="WidgetException">Its provider is unknown, its credential is missing, unreadable or bound elsewhere, or its values break a rule.</exception>
    public async Task<ModelConnection> OpenAsync(Assistant row, CancellationToken cancellationToken)
    {
        var (connection, problem) = await TryOpenAsync(row, cancellationToken).ConfigureAwait(false);
        return connection ?? throw new WidgetException(problem!.Message, problem.Advice);
    }

    /// <summary>What stops an assistant row, saved or about to be, from being used: the checks of every open, for a save.</summary>
    /// <param name="row">The assistant.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The problem, or <see langword="null"/> when it can be opened.</returns>
    public async Task<ConnectionProblem?> CheckAsync(Assistant row, CancellationToken cancellationToken) =>
        (await TryOpenAsync(row, cancellationToken).ConfigureAwait(false)).Problem;

    /// <summary>
    /// Asks an assistant's provider which models it offers, through the same checks as every open, so a secret never
    /// goes to a host it isn't bound to.
    /// </summary>
    /// <param name="row">The assistant, saved or about to be.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The model names, or why they couldn't be listed. A provider that can't list its models gives none.</returns>
    public async Task<(IReadOnlyList<string> Models, ConnectionProblem? Problem)> ListModelsAsync(Assistant row, CancellationToken cancellationToken)
    {
        var (connection, problem) = await TryOpenAsync(row, cancellationToken).ConfigureAwait(false);
        if (connection is null)
        {
            return ([], problem);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(HttpCredentialKind.TestTimeout);
        try
        {
            return (await connection.Kind.ListModelsAsync(connection.Values, timeout.Token).ConfigureAwait(false), null);
        }
        catch (Exception exception) when (ProviderErrors.Classify(exception, cancellationToken) is { } failure)
        {
            var described = ProviderErrors.Describe(failure, row.Name, null);
            return ([], new ConnectionProblem(ModelsField, described.Message, described.Recommendation ?? "Type the model names instead."));
        }
        catch (System.Text.Json.JsonException)
        {
            // An answer that isn't a list of models comes from another kind of server at that address.
            return ([], new ConnectionProblem(ModelsField, $"The server of the assistant \"{row.Name}\" sent an answer NeuRail couldn't read.", "Check its address, or type the model names instead."));
        }
    }

    private async Task<(ModelConnection? Connection, ConnectionProblem? Problem)> TryOpenAsync(Assistant row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        const string EditAdvice = "Edit the assistant under Assistants and save it again.";
        if (kinds.Find(row.Provider) is not { IsAssistant: true } kind)
        {
            return (null, new ConnectionProblem(
                "provider",
                string.IsNullOrEmpty(row.Provider)
                    ? $"The assistant \"{row.Name}\" has no provider."
                    : $"The assistant \"{row.Name}\" has the provider \"{row.Provider}\", which this server doesn't offer.",
                "Edit the assistant under Assistants: pick its provider and say where it is."));
        }

        var settings = ReadSettings(row);
        var secrets = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(row.CredentialName))
        {
            var key = await db.ApiKeys.AsNoTracking().FirstOrDefaultAsync(key => key.Name == row.CredentialName, cancellationToken).ConfigureAwait(false);
            if (key is null)
            {
                return (null, new ConnectionProblem(
                    CredentialField,
                    $"The assistant \"{row.Name}\" names the credential \"{row.CredentialName}\", which this workspace doesn't have.",
                    "Add it under Credentials, or pick another one on the assistant."));
            }

            if (BindingProblem(row.Name, kind, settings, key) is { } refused)
            {
                return (null, new ConnectionProblem(CredentialField, refused, BindingAdvice));
            }

            try
            {
                secrets[kind.SecretField!] = vault.Unprotect(key.ProtectedValue);
            }
            catch (CryptographicException)
            {
                return (null, new ConnectionProblem(
                    CredentialField,
                    $"The secret of the credential \"{key.Name}\" can't be read on this server.",
                    "Enter it again under Credentials; this happens when the server's data protection keys were replaced."));
            }
        }

        var values = new CredentialValues(settings, secrets);

        // The checks of a save run at every open: a row saved before a rule existed, such as no secrets over plain http,
        // must not get around it.
        if (kind.Fields.FirstOrDefault(field => field.Required && string.IsNullOrEmpty(values.Get(field.Id))) is { } missing)
        {
            return (null, new ConnectionProblem(
                missing.Secret ? CredentialField : missing.Id,
                $"The assistant \"{row.Name}\" can't be used: it has no {(missing.Secret ? "credential, and " + kind.Name + " needs its " + missing.Label : missing.Label)}.",
                EditAdvice));
        }

        return kind.Validate(values).FirstOrDefault() is { } problem
            ? (null, new ConnectionProblem(
                kind.Fields.Any(field => field.Id == problem.Field && field.Secret) ? CredentialField : problem.Field,
                $"The assistant \"{row.Name}\" can't be used: {problem.Message}",
                EditAdvice))
            : (new ModelConnection(row.Name, kind, values), null);
    }

    /// <summary>
    /// Why a credential's secret may not go where an assistant sends it (R10.3), or <see langword="null"/> when it may:
    /// the provider must take a secret, and the host of the assistant's address must be one of the credential's hosts.
    /// </summary>
    /// <param name="assistant">The assistant's name, for the message.</param>
    /// <param name="kind">Its provider.</param>
    /// <param name="settings">Its address and other settings.</param>
    /// <param name="key">The credential it names.</param>
    /// <returns>The refusal, without the secret.</returns>
    public static string? BindingProblem(string assistant, ICredentialKind kind, IReadOnlyDictionary<string, string> settings, ApiKey key)
    {
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentNullException.ThrowIfNull(key);
        if (kind.SecretField is null)
        {
            return $"{kind.Name} takes no credential, so \"{assistant}\" can't send \"{key.Name}\".";
        }

        var host = kind.HostOf(new CredentialValues(settings, new Dictionary<string, string>()));
        var hosts = ApiKeyHosts.Read(key.Hosts);
        return ApiKeyHosts.Allows(hosts, host)
            ? null
            : $"The credential \"{key.Name}\" is bound to {(hosts.Count == 0 ? "no host" : string.Join(", ", hosts))}, so the assistant \"{assistant}\" can't send it to {host ?? "its address"}.";
    }

    /// <summary>Whether an assistant keeps data on this computer or the private network (sovereignty): its address decides, and no secret is read.</summary>
    /// <param name="row">The assistant.</param>
    /// <param name="kinds">The providers this server offers.</param>
    /// <returns><see langword="false"/> for an external provider, or one this server doesn't know.</returns>
    public static bool IsLocal(Assistant row, CredentialKindRegistry kinds)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(kinds);
        return kinds.Find(row.Provider) is { IsAssistant: true } kind && kind.IsLocal(new CredentialValues(ReadSettings(row), new Dictionary<string, string>()));
    }

    /// <summary>Reads an assistant's settings; unreadable JSON reads as none.</summary>
    /// <param name="row">The assistant.</param>
    /// <returns>The values by field id.</returns>
    public static Dictionary<string, string> ReadSettings(Assistant row)
    {
        ArgumentNullException.ThrowIfNull(row);
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(string.IsNullOrWhiteSpace(row.Settings) ? "{}" : row.Settings) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Reads the models an assistant lists; unreadable JSON reads as none.</summary>
    /// <param name="row">The assistant.</param>
    /// <returns>The model names, the default first.</returns>
    public static IReadOnlyList<string> ReadModels(Assistant row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (string.IsNullOrWhiteSpace(row.Models))
        {
            return string.IsNullOrWhiteSpace(row.Model) ? [] : [row.Model];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(row.Models) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

/// <summary>An open connection to a model server, secrets included. It never leaves the server.</summary>
/// <param name="Name">The assistant it was found by.</param>
/// <param name="Kind">Its provider.</param>
/// <param name="Values">Its address and secrets.</param>
public sealed record ModelConnection(string Name, ICredentialKind Kind, CredentialValues Values)
{
    /// <summary>Whether data sent through it stays on this computer or the private network.</summary>
    public bool IsLocal => Kind.IsLocal(Values);
}

/// <summary>What a check before a run needs to know of an assistant; it holds no secret.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Provider">Its provider, or <see langword="null"/> when this server doesn't offer it.</param>
/// <param name="IsLocal">Whether data sent through it stays on this computer or the private network.</param>
/// <param name="Temperature">The temperature its saved setup sets, if any.</param>
/// <param name="MaxOutputTokens">The most tokens its saved setup lets a reply have, if any.</param>
public sealed record AssistantFacts(string Name, ICredentialKind? Provider, bool IsLocal, double? Temperature, int? MaxOutputTokens);

/// <summary>What stops an assistant from being used; it holds no secret.</summary>
/// <param name="Field">What it is about: <c>provider</c>, <c>credential</c>, or a field of the provider such as <c>baseUrl</c>.</param>
/// <param name="Message">What is wrong.</param>
/// <param name="Advice">What to do about it.</param>
public sealed record ConnectionProblem(string Field, string Message, string Advice);
