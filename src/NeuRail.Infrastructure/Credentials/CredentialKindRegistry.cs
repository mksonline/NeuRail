namespace NeuRail.Infrastructure.Credentials;

/// <summary>The credential kinds this server offers, by id, in registration order.</summary>
public sealed class CredentialKindRegistry
{
    /// <summary>Creates the registry.</summary>
    /// <param name="kinds">The kinds; each id once.</param>
    /// <exception cref="ArgumentException">Two kinds share an id.</exception>
    public CredentialKindRegistry(IEnumerable<ICredentialKind> kinds)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        Kinds = [.. kinds];
        var duplicate = Kinds.GroupBy(kind => kind.Id, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            throw new ArgumentException($"Two credential kinds have the id \"{duplicate.Key}\".", nameof(kinds));
        }
    }

    /// <summary>The kinds, in registration order.</summary>
    public IReadOnlyList<ICredentialKind> Kinds { get; }

    /// <summary>Finds a kind by id.</summary>
    /// <param name="id">The kind id, for example <c>ollama</c>.</param>
    /// <returns>The kind, or <see langword="null"/> when there is none with that id.</returns>
    public ICredentialKind? Find(string? id) => Kinds.FirstOrDefault(kind => string.Equals(kind.Id, id, StringComparison.Ordinal));
}
