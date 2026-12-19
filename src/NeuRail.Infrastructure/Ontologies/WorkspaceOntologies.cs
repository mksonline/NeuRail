using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Infrastructure.Ontologies;

/// <summary>
/// The widgets' way into the workspace's ontologies (<see cref="IOntologies"/>, C5): finds an ontology by name in the
/// caller's workspace (the DbContext's filter) and reads its saved document with <see cref="OntologySerializer"/>.
/// </summary>
/// <param name="db">The workspace-scoped database.</param>
public sealed class WorkspaceOntologies(NeuRailDbContext db) : IOntologies
{
    /// <inheritdoc />
    public async Task<OntologyDocument?> FindAsync(string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);
        var bare = name.StartsWith(ReferenceSyntax.Ontology.Prefix, StringComparison.OrdinalIgnoreCase) ? name[ReferenceSyntax.Ontology.Prefix.Length..] : name;
        var row = await db.Ontologies.AsNoTracking().FirstOrDefaultAsync(each => each.Name == bare, cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            return null;
        }

        var read = OntologySerializer.Read(row.Document, row.Format);
        return read.Document
            ?? throw new WidgetException($"The ontology \"{row.Name}\" can't be read.", "Open it on the Ontologies page and fix the problems listed there.");
    }
}
