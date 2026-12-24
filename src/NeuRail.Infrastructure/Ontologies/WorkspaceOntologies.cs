using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Descriptions;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Infrastructure.Ontologies;

/// <summary>
/// The widgets' way into the workspace's ontologies (<see cref="IOntologies"/>, C5): finds an ontology by name in the
/// caller's workspace (the DbContext's filter), reads its saved document with <see cref="OntologySerializer"/> and lays what
/// people said on its sources under it (R6.12), so every run uses it so.
/// </summary>
/// <param name="db">The workspace-scoped database.</param>
public sealed class WorkspaceOntologies(NeuRailDbContext db) : IOntologies
{
    /// <inheritdoc />
    public async Task<OntologyDocument?> FindAsync(string name, CancellationToken cancellationToken) =>
        (await ReadAsync(name, cancellationToken).ConfigureAwait(false))?.Laid;

    /// <summary>Finds an ontology as it is stored and as a run uses it, for a read that must tell the two apart (<see cref="Tables.MapLowerings"/>).</summary>
    /// <param name="name">Its name, with or without <c>$onto:</c>.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>Both; <see langword="null"/> when the workspace has no ontology of the name.</returns>
    /// <exception cref="WidgetException">The stored document can't be read.</exception>
    internal async Task<LaidOntology?> ReadAsync(string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);
        var bare = name.StartsWith(ReferenceSyntax.Ontology.Prefix, StringComparison.OrdinalIgnoreCase) ? name[ReferenceSyntax.Ontology.Prefix.Length..] : name;
        var row = await db.Ontologies.AsNoTracking().FirstOrDefaultAsync(each => each.Name == bare, cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            return null;
        }

        var read = OntologySerializer.Read(row.Document, row.Format);
        return read.Document is { } document
            ? new LaidOntology(document, await LaidAsync(db, document, cancellationToken).ConfigureAwait(false))
            : throw new WidgetException($"The ontology \"{row.Name}\" can't be read.", "Open it on the Ontologies page and fix the problems listed there.");
    }

    /// <summary>An ontology as a run uses it: with what people said on its sources where it is silent.</summary>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="document">The ontology as it is stored.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The ontology; the same one when nobody edited its sources.</returns>
    public static async Task<OntologyDocument> LaidAsync(NeuRailDbContext db, OntologyDocument document, CancellationToken cancellationToken) =>
        OntologyLayers.Over(document, await LayersAsync(db, document, cancellationToken).ConfigureAwait(false));

    /// <summary>What people said on the sources of an ontology's things, as <see cref="OntologyLayers.Over"/> takes it.</summary>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="document">The ontology as it is stored.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>One thing per edited table or file; an empty document when nobody edited these sources.</returns>
    public static Task<OntologyDocument> LayersAsync(NeuRailDbContext db, OntologyDocument document, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(document);
        return SourceEditStore.LayersAsync(db, document, cancellationToken);
    }
}

/// <summary>An ontology as it is stored, and with what people said on its sources.</summary>
/// <param name="Map">As it is stored.</param>
/// <param name="Laid">As a run uses it; the same object when nobody edited its sources.</param>
internal sealed record LaidOntology(OntologyDocument Map, OntologyDocument Laid);
