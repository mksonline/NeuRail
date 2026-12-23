namespace NeuRail.Infrastructure.Tables.Engines;

/// <summary>The database engines this server offers, by id, in registration order.</summary>
internal sealed class DatabaseEngines
{
    /// <summary>Creates the registry.</summary>
    /// <param name="engines">The engines; each id once.</param>
    /// <exception cref="ArgumentException">Two engines share an id.</exception>
    public DatabaseEngines(IEnumerable<DatabaseEngine> engines)
    {
        ArgumentNullException.ThrowIfNull(engines);
        All = [.. engines];
        var duplicate = All.GroupBy(engine => engine.Id, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            throw new ArgumentException($"Two database engines have the id \"{duplicate.Key}\".", nameof(engines));
        }
    }

    /// <summary>Gets the engines, in registration order.</summary>
    public IReadOnlyList<DatabaseEngine> All { get; }

    /// <summary>Gets the ids to choose from, for a message: <c>sqlite or sqlserver</c>.</summary>
    public string Choices => All.Count < 2
        ? string.Concat(All.Select(engine => engine.Id))
        : $"{string.Join(", ", All.Take(All.Count - 1).Select(engine => engine.Id))} or {All[^1].Id}";

    /// <summary>Finds an engine by id.</summary>
    /// <param name="id">The engine id, as a credential stores it.</param>
    /// <returns>The engine, or <see langword="null"/> when there is none with that id.</returns>
    public DatabaseEngine? Find(string? id) => All.FirstOrDefault(engine => string.Equals(engine.Id, id, StringComparison.Ordinal));
}
