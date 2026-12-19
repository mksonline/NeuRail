using System.Text.Json.Nodes;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Core.Widgets;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Ontologies;
using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client.Editor.Properties;

/// <summary>
/// The Ontology field (R2.21): a workspace ontology as <c>$onto:Name</c>, a New ontology button that creates one named
/// after the project (Q-O6), and Open the map, which takes the sources linked into this widget, or the widget's own
/// source, so the map drafts them as it opens. Sources are read from the widgets' descriptors (their database, store and
/// path fields), never from widget types (golden rule 2).
/// </summary>
public sealed partial class OntologyPropertyEditor
{
    [Inject]
    private IOntologyApi Ontologies { get; set; } = default!;

    [Inject]
    private NavigationManager Navigation { get; set; } = default!;

    [Inject]
    private OntologyMapLaunch Launch { get; set; } = default!;

    private bool _busy;
    private string? _error;

    private IEnumerable<string> References
    {
        get
        {
            var names = (Session.Ontologies?.Keys ?? Session.Names.Ontologies).Order(StringComparer.OrdinalIgnoreCase).Select(ReferenceSyntax.Ontology.Reference).ToList();
            return Text.Length > 0 && !names.Contains(Text, StringComparer.OrdinalIgnoreCase) ? [.. names, Text] : names;
        }
    }

    private string? Name => OntologyReference.TryParse(Text, out var reference) ? reference!.Name : null;

    private Guid? OntologyId => Name is { } name && Session.Ontologies?.TryGetValue(name, out var summary) == true ? summary.Id : null;

    private string? Helper => Session.HealthOf(Node)?.Text ?? (Session.Ontologies is { Count: 0 } ? "No ontologies yet: New ontology creates one for this project." : null);

    /// <summary>The sources this widget describes: those linked into it, else its own.</summary>
    internal IReadOnlyList<OntologySourceDto> Sources
    {
        get
        {
            var upstream = Session.Model.Links.Where(link => link.To.WidgetId == Node.Id).Select(link => Session.Model.Find(link.From.WidgetId)).OfType<EditorNode>().Distinct().ToList();
            return [.. (upstream.Count > 0 ? upstream : [Node]).Select(SourceOf).OfType<OntologySourceDto>().Distinct().Take(10)];
        }
    }

    // A widget's source: its database credential, or its store with the path inside it.
    private OntologySourceDto? SourceOf(EditorNode node)
    {
        string? Value(string editor) => node.Descriptor?.Properties.FirstOrDefault(property => property.Editor == editor) is { } property
            && node.ValueOf(property) is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;

        if (Value(Editors.Credential) is { } credential && Session.DatabaseCredentials.Contains(credential))
        {
            return new OntologySourceDto(credential);
        }

        return Value(Editors.Store) is { } store && ReferenceSyntax.Store.ReferencedNames(store) is [_] ? new OntologySourceDto(store, Value(Editors.Path)) : null;
    }

    private async Task CreateAsync()
    {
        _busy = true;
        _error = null;
        try
        {
            var name = FreeName();
            var created = await Ontologies.CreateOntologyAsync(new OntologyInputDto(name, $"What {Session.ProjectName ?? "this project"}'s data means.", OntologyFormat.Yaml, string.Empty), CancellationToken.None);
            var all = Session.Ontologies?.Values.ToList() ?? [];
            all.Add(new OntologySummaryDto(created.Id, created.Name, created.Description, 0, 0, false, created.UpdatedAt, created.UpdatedBy));
            Session.SetOntologies(all);
            SetText(ReferenceSyntax.Ontology.Reference(created.Name));
        }
        catch (ApiException exception)
        {
            _error = exception.Message;
        }
        finally
        {
            _busy = false;
        }
    }

    // The project's name as a reference name, numbered when taken: "Sales report" → Sales_report, Sales_report_2.
    private string FreeName()
    {
        var stem = new string([.. (Session.ProjectName ?? "Data").Trim().Select(c => ReferenceNames.IsPart(c) ? c : '_')]).Trim('_');
        stem = stem.Length == 0 || !ReferenceNames.IsStart(stem[0]) ? "Data_" + stem : stem;
        stem = stem[..Math.Min(stem.Length, 60)];
        var taken = Session.Ontologies?.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        var name = stem;
        for (var n = 2; taken.Contains(name); n++)
        {
            name = $"{stem}_{n}";
        }

        return name;
    }

    private void Open()
    {
        if (OntologyId is not { } id)
        {
            return;
        }

        Launch.Leave(id, Sources, Navigation.ToBaseRelativePath(Navigation.Uri));
        Navigation.NavigateTo($"ontologies/{id}?view=map");
    }
}
