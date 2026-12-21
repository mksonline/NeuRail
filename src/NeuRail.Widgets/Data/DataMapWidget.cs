using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Data;

/// <summary>
/// A map of the things in the linked sources and how they connect (R2.21, C6): a view onto a shared workspace
/// ontology (Q-O6). Link Data Tables (their Source output) and Data Sources (their Knowledge output) into it; the
/// ontology field opens the Data Map editor, which drafts the sources' things. A run passes the ontology downstream.
/// </summary>
[Widget(TypeId, "Data Map", "Data", Icon = "Hub", Keywords = "ontology, schema, relationships, entities, meaning",
    Description = "Describes what your linked data means and how it connects, as things and links on a map.")]
public sealed class DataMapWidget : WidgetBase
{
    /// <summary>The widget's type id.</summary>
    public const string TypeId = "flowchemy.data-map";

    /// <summary>The tables to describe, from Data Tables' Source output.</summary>
    [Input("Tables", Multiple = true, Required = false, Description = "Link Data Tables' Source output: their tables become things on the map.")]
    public Input<TableSource> Tables { get; } = new();

    /// <summary>The document stores to describe, from Data Sources' Knowledge output.</summary>
    [Input("Documents", Multiple = true, Required = false, Description = "Link Data Sources' Knowledge output: what their documents are about becomes things on the map.")]
    public Input<Knowledge> Documents { get; } = new();

    /// <summary>The ontology the map shows.</summary>
    [Output("Ontology", Description = "What the data means and how it connects. Link it to Chat so it asks the right source and joins on confirmed links only.")]
    public Output<OntologyDocument> Ontology { get; } = new();

    /// <summary>The workspace ontology this map edits, as <c>$onto:Name</c>.</summary>
    [Property("Ontology", Required = true, Editor = Editors.Ontology, Placeholder = "e.g. $onto:Sales",
        Description = "The workspace ontology this map shows and edits. Open the map to name things and draw links.")]
    public string? OntologyName { get; set; }

    /// <inheritdoc />
    public override IEnumerable<ValidationIssue> Validate()
    {
        if (OntologyField.Check(OntologyName, "ontologyName") is { } issue)
        {
            yield return issue;
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        // Validation has already asked for the name: it is required and a single $onto: reference.
        var name = OntologyField.NameOf(OntologyName) ?? string.Empty;
        var document = await context.Services.GetRequiredService<IOntologies>().FindAsync(name, cancellationToken)
            ?? throw new WidgetException($"This workspace has no ontology named \"{name}\".", "Pick another in the Ontology field, or create it there.");

        // The output carries the workspace name the ontology is saved under, not the document's own name, so Chat checks
        // its reads against this ontology when no linked Data Table names one (M12e).
        context.Set(Ontology, document with { Name = name });
    }
}
