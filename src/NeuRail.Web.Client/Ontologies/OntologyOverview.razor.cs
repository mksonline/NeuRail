using Microsoft.AspNetCore.Components;
using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>The panel's Details when nothing is selected: the whole ontology.</summary>
public sealed partial class OntologyOverview
{
    // A list this long is read; a longer one is searched, and building all of it would slow the graph down as it opens.
    private const int First = 30;

    private bool _allThings;
    private bool _allLinks;

    /// <summary>The ontology.</summary>
    [Parameter]
    [EditorRequired]
    public OntologyDocument Document { get; set; } = default!;

    /// <summary>Its picture.</summary>
    [Parameter]
    [EditorRequired]
    public OntologyGraph Graph { get; set; } = default!;

    /// <summary>A thing's colour as a style, for its dot.</summary>
    [Parameter]
    [EditorRequired]
    public Func<string, string> DotStyle { get; set; } = default!;

    /// <summary>Raised when someone picks a thing or a link.</summary>
    [Parameter]
    public EventCallback<OntologySelection> SelectionChanged { get; set; }

    /// <summary>Raised when someone presses Check on data.</summary>
    [Parameter]
    public EventCallback Check { get; set; }

    /// <summary>Whether Check on data can run now.</summary>
    [Parameter]
    public bool CanCheck { get; set; }

    /// <summary>Whether it is running.</summary>
    [Parameter]
    public bool Checking { get; set; }

    /// <summary>Why the last one failed.</summary>
    [Parameter]
    public string? CheckProblem { get; set; }

    /// <summary>What the last one found.</summary>
    [Parameter]
    public OntologySampleReport? Report { get; set; }

    /// <summary>Whether everything the last check found still holds after the edits since.</summary>
    [Parameter]
    public bool ReportHolds { get; set; }

    /// <summary>Raised when someone accepts or dismisses a suggestion.</summary>
    [Parameter]
    public EventCallback<GraphAnswer> Answered { get; set; }

    /// <summary>Raised when someone accepts every suggestion.</summary>
    [Parameter]
    public EventCallback AcceptAll { get; set; }

    /// <summary>The ontology's name.</summary>
    [Parameter]
    public string? Name { get; set; }

    /// <summary>Changes the name and says why it can't.</summary>
    [Parameter]
    public Func<string, Task<string?>>? NameChanged { get; set; }

    /// <summary>What the ontology is about.</summary>
    [Parameter]
    public string? Description { get; set; }

    /// <summary>Raised when the description changed.</summary>
    [Parameter]
    public EventCallback<string> DescriptionChanged { get; set; }

    /// <summary>Raised when someone wants to add a source.</summary>
    [Parameter]
    public EventCallback AddSource { get; set; }

    private int Drafts => Document.Classes.Values.Count(thing => !thing.IsConfirmed) + OntologyMapEdits.Links(Document).Count(link => !link.Confirmed && OntologyMapEdits.WhyNotConfirm(Document, link.Thing, link.Name) is null);

    private IReadOnlyList<OntologySuggestion> Suggestions => OntologySuggestions.Open(Report, Model.Layout, Document);

    // Silence would look as if there were nothing to suggest.
    private string? TooFew => Report?.TooFewRows.Where(Document.Classes.ContainsKey).ToList() is { Count: > 0 } things
        ? $"{string.Join(", ", things.Take(5))}{(things.Count > 5 ? $" and {things.Count - 5} more" : string.Empty)}: too few rows to tell more ({IOntologySampleChecker.MinRowsToSuggest} needed)."
        : null;

    private IReadOnlyList<GraphBox> Sources => Graph.Boxes;

    private int Confirmed => (Model.Effective ?? Document).Classes.Values.Count(thing => thing.IsConfirmed);

    private string CoverageText => Document.Classes.Count == 0 ? "Nothing described yet" : $"Chat understands {Confirmed} of {OntologyGraph.Count(Document.Classes.Count, "thing")}";

    private string RingStyle => FormattableString.Invariant($"stroke-dasharray:{(Document.Classes.Count == 0 ? 0 : 97.4 * Confirmed / Document.Classes.Count):0.#} 97.4");

    private Task<string?> NameAsync(string name) => NameChanged?.Invoke(name) ?? Task.FromResult<string?>(null);

    private async Task<string?> DescribeAsync(string text)
    {
        await DescriptionChanged.InvokeAsync(text);
        return null;
    }

    private Task ConfirmAllAsync() => EditAsync(OntologyMapEdits.ConfirmAll, "Confirm all drafts");

    private Task BringBackAsync(string thing) => EditAsync(
        document => Model.SavedDocument is { } saved ? OntologyDiff.Reset(document, saved, OntologyScope.ForThing(thing)) : document, $"Bring {thing} back", () => OntologySelection.OfThing(thing));

    private async Task ResetAsync(OntologyScope scope, bool keepAddedLinks = true)
    {
        if (Model.Reset(scope, keepAddedLinks))
        {
            await Changed.InvokeAsync(null);
        }
    }

    private async Task ResetEverythingAsync()
    {
        if (Model.IsSource)
        {
            // Nobody adds a link here, so there is nothing to ask; Undo takes it back.
            await ResetAsync(OntologyScope.Whole, keepAddedLinks: false);
            return;
        }

        var keep = await Dialogs.ShowMessageBoxAsync(new MudBlazor.MessageBoxOptions
        {
            Title = "Reset everything?",
            Message = "The ontology goes back to what NeuRail guessed from the columns. Links you added yourself can stay. Undo takes it back.",
            YesText = "Reset, keep my links",
            NoText = "Reset my links too",
            CancelText = "Cancel",
        });
        if (keep is { } answer)
        {
            await ResetAsync(OntologyScope.Whole, answer);
        }
    }
}
