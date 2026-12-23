using Microsoft.AspNetCore.Components;
using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>
/// Peek (spec §6.3): a few rows of a thing as the text describes it now, saved or not. The server masks a detail by the
/// stricter of its label here and its saved one, so lowering a label shows nothing before it is saved with its reason.
/// </summary>
public sealed partial class ThingPeek
{
    private bool _open;
    private string? _text;
    private string? _problem;
    private IReadOnlyList<IReadOnlyList<OntologyPeekCell>>? _rows;

    /// <summary>The editor's state.</summary>
    [Parameter]
    [EditorRequired]
    public OntologyEditorModel Model { get; set; } = default!;

    /// <summary>The ontology's id.</summary>
    [Parameter]
    public Guid OntologyId { get; set; }

    /// <summary>The thing.</summary>
    [Parameter]
    [EditorRequired]
    public string Thing { get; set; } = default!;

    /// <summary>Whether the page is busy.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    [Inject]
    private IOntologyApi Ontologies { get; set; } = default!;

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (_open && _text != Model.Text)
        {
            // The rows were read, and masked, for another text.
            _open = false;
        }
    }

    private async Task ToggleAsync()
    {
        _open = !_open;
        if (!_open)
        {
            return;
        }

        (_rows, _problem, _text) = (null, null, Model.Text);
        try
        {
            var peek = await Ontologies.PeekOntologyAsync(OntologyId, new OntologySampleDto(Model.Text, Model.Format, Thing), CancellationToken.None);
            if (_text == Model.Text)
            {
                _rows = peek.Rows;
            }
        }
        catch (ApiException exception)
        {
            _problem = exception.Explanation;
        }
    }
}
