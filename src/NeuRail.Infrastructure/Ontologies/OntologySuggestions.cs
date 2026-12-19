using NeuRail.Core.Ontology;
using NeuRail.Core.Widgets;

namespace NeuRail.Infrastructure.Ontologies;

/// <summary>
/// Refreshes an ontology's suggested baseline (spec §5.3): reads each source with the introspector that handles it and
/// merges what they found into one draft, keeping the earlier baseline's things from sources not read again. Every
/// thing, detail and link it drafts has <c>neurail.status: draft</c> until the user confirms it.
/// </summary>
/// <param name="introspectors">The introspectors: databases, and CSV or Excel files.</param>
public sealed class OntologySuggestions(IEnumerable<IOntologyIntrospector> introspectors)
{
    /// <summary>The most sources one refresh reads.</summary>
    public const int MaxSources = 10;

    /// <summary>Drafts the suggested baseline from the sources.</summary>
    /// <param name="name">The ontology's name.</param>
    /// <param name="baseline">The earlier baseline, or <see langword="null"/>.</param>
    /// <param name="sources">The sources to read, at most <see cref="MaxSources"/>.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <param name="helper">A model that drafts what documents are about, or <see langword="null"/> for cards by hand.</param>
    /// <returns>The new baseline.</returns>
    /// <exception cref="WidgetException">A source can't be read; the message says which and what to do.</exception>
    public async Task<OntologyDocument> RefreshAsync(
        string name, OntologyDocument? baseline, IReadOnlyList<OntologySource> sources, CancellationToken cancellationToken, OntologyHelper? helper = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var builder = new OntologyDraftBuilder(baseline, sources.Select(source => source.Name));
        foreach (var source in sources.Take(MaxSources))
        {
            var reader = introspectors.OfType<SchemaIntrospector>().FirstOrDefault(each => each.CanRead(source))
                ?? throw new WidgetException($"NeuRail can't draft suggestions from \"{source.Name}\".", "Pick a database credential, a CSV or Excel file in a store, or a store's documents.");
            var (tables, links) = reader is DocumentOntologyIntrospector documents
                ? await documents.ReadAsync(source, helper, cancellationToken).ConfigureAwait(false)
                : await reader.ReadAsync(source, cancellationToken).ConfigureAwait(false);
            builder.Add(source.Name, tables, links);
        }

        var draft = builder.Build(name);
        return baseline is null ? draft : draft with { Id = baseline.Id ?? draft.Id, Description = baseline.Description };
    }
}
