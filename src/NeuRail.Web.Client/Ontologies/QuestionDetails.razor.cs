using Microsoft.AspNetCore.Components;
using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>The panel's Details while a question is tried (spec §5.8): what Chat would do with it, from <see cref="QuestionPreview"/>.</summary>
public sealed partial class QuestionDetails
{
    // Names that are read at a glance; the graph shows the rest.
    private const int Listed = 12;

    private string? _problem;

    /// <summary>What Chat would do.</summary>
    [Parameter]
    [EditorRequired]
    public QuestionPreview Preview { get; set; } = default!;

    /// <summary>The ontology as a picture, for its links as sentences.</summary>
    [Parameter]
    [EditorRequired]
    public OntologyGraph Graph { get; set; } = default!;

    /// <summary>Raised when someone picks a draft.</summary>
    [Parameter]
    public EventCallback<OntologySelection> SelectionChanged { get; set; }

    /// <summary>Raised when someone is done with the question.</summary>
    [Parameter]
    public EventCallback Ended { get; set; }

    private string Summary =>
        Preview.Things.Count == 0 ? "Nothing on this map is confirmed yet, so Chat would use none of it."
        : (Preview.NamedNothing ? $"The question names nothing {(Preview.Drafts.Count > 0 ? "confirmed" : "on this map")}, so Chat would look at everything confirmed: {Some(Preview.Things)}" : $"Chat would use {Some(Preview.Things)}")
            + (Preview.Truncated ? " That is more than fits, so it would be told only a part." : string.Empty);

    private static string Some(IReadOnlyList<string> names) =>
        names.Count <= Listed ? $"{string.Join(", ", names)}." : $"{string.Join(", ", names.Take(Listed))} and {names.Count - Listed} more.";

    private static string Name(OntologySelection draft) => draft.Kind == OntologySelectionKind.Link ? $"{draft.Thing}: {OntologyNames.Words(draft.Link!)}" : draft.Thing!;

    private async Task ConfirmAsync(OntologySelection draft)
    {
        _problem = draft.Kind == OntologySelectionKind.Link && Model.Document is { } document && OntologyMapEdits.WhyNotConfirm(document, draft.Thing!, draft.Link!) is { } reason
            ? $"It can't be confirmed yet. {reason}"
            : await EditAsync(
                now => draft.Kind == OntologySelectionKind.Link ? OntologyMapEdits.ConfirmLink(now, draft.Thing!, draft.Link!, null) : OntologyMapEdits.Confirm(now, draft.Thing!),
                $"Confirm {Name(draft)}");
    }
}
