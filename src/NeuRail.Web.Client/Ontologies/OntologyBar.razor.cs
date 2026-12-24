using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>
/// The bar under the picture of an ontology (spec §6): edit by typing, which proposes changes
/// from plain sentences (a helper model may rewrite one the fixed grammar doesn't know), and Try a question, which says what
/// a question touches without running anything.
/// </summary>
public sealed partial class OntologyBar
{
    private readonly List<OntologyProposal> _proposals = [];
    private OntologyDocument? _previewed;
    private string? _question;
    private string? _command;
    private string? _problem;

    /// <summary>The editor's state, shared with the text view.</summary>
    [Parameter]
    [EditorRequired]
    public OntologyEditorModel Model { get; set; } = default!;

    /// <summary>The ontology's id, for the helper model.</summary>
    [Parameter]
    public Guid OntologyId { get; set; }

    /// <summary>The helper model's assistant, if one is chosen.</summary>
    [Parameter]
    public string? Helper { get; set; }

    /// <summary>Raised when someone picks another helper model.</summary>
    [Parameter]
    public EventCallback<string?> HelperChanged { get; set; }

    /// <summary>The workspace's assistants, to pick the helper model from.</summary>
    [Parameter]
    public IReadOnlyList<string> Assistants { get; set; } = [];

    /// <summary>Whether the page is busy.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Raised after a proposal changed the document.</summary>
    [Parameter]
    public EventCallback Changed { get; set; }

    /// <summary>Raised when the question or the document changed what the question touches; <see langword="null"/> without a question.</summary>
    [Parameter]
    public EventCallback<QuestionPreview?> Previewed { get; set; }

    /// <summary>Raised when the list of proposals changed, so the graph can draw them.</summary>
    [Parameter]
    public EventCallback<IReadOnlyList<OntologyProposal>> Proposed { get; set; }

    [Inject]
    private IOntologyApi Ontologies { get; set; } = default!;

    private OntologyDocument? Document => Model.Document;

    private static string CommandHint => OntologyCommands.Examples[0];

    // A text that doesn't read for a moment, while it is typed, doesn't end the question: what it showed stays until it reads.
    /// <inheritdoc />
    protected override Task OnParametersSetAsync() =>
        _question is not null && Document is not null && !ReferenceEquals(_previewed, Model.Effective) ? AskAsync(_question) : Task.CompletedTask;

    /// <summary>Clears the question, as someone who is done with it does.</summary>
    /// <returns>A task that completes when the page knows.</returns>
    public Task EndQuestionAsync() => AskAsync(null);

    /// <summary>Applies or drops a proposal from outside the list.</summary>
    /// <param name="id">Which one; one that is gone does nothing.</param>
    /// <param name="yes">Whether to apply it.</param>
    /// <returns>A task that completes when it is done.</returns>
    public async Task AnswerAsync(Guid id, bool yes)
    {
        if (_proposals.Find(each => each.Id == id) is { } proposal)
        {
            await (yes ? ApplyProposal(proposal) : DropAsync(proposal));
            StateHasChanged();
        }
    }

    private Task AskAsync(string? question)
    {
        _question = question;
        _previewed = Model.Effective;
        return Previewed.InvokeAsync(Document is null || string.IsNullOrWhiteSpace(question) ? null : QuestionPreview.Of(Model.Effective ?? Document, question));
    }

    private Task QuestionKeyAsync(KeyboardEventArgs args) => args.Key == "Escape" && !string.IsNullOrEmpty(_question) ? AskAsync(null) : Task.CompletedTask;

    private Task DropAsync(OntologyProposal proposal)
    {
        _proposals.Remove(proposal);
        return Proposed.InvokeAsync([.. _proposals]);
    }

    private async Task CommandKeyAsync(KeyboardEventArgs args)
    {
        if (args.Key == "Enter")
        {
            await ProposeAsync();
        }
    }

    private async Task ProposeAsync()
    {
        if (Document is null || string.IsNullOrWhiteSpace(_command))
        {
            return;
        }

        var sentence = _command.Trim();
        var (proposal, problem) = OntologyCommands.Parse(sentence, Document);
        if (proposal is not null)
        {
            _proposals.Add(proposal);
            _command = null;
            _problem = null;
            await Proposed.InvokeAsync([.. _proposals]);
            return;
        }

        if (string.IsNullOrWhiteSpace(Helper))
        {
            _problem = problem;
            return;
        }

        // The helper only rewrites the sentence into the fixed grammar; each line is read by the grammar again.
        try
        {
            var reply = await Ontologies.InterpretOntologyAsync(OntologyId, new OntologyInterpretDto(sentence, Helper, [.. Document.Classes.Keys.Take(100)]), CancellationToken.None);
            var understood = reply.Lines.Select(line => OntologyCommands.Parse(line, Document).Proposal).OfType<OntologyProposal>().ToList();
            _proposals.AddRange(understood);
            await Proposed.InvokeAsync([.. _proposals]);
            _problem = understood.Count == 0 ? "The helper model didn't find a change in that sentence." : null;
            _command = understood.Count == 0 ? _command : null;
        }
        catch (ApiException exception)
        {
            _problem = exception.Explanation;
        }
    }

    private async Task ApplyProposal(OntologyProposal proposal)
    {
        await DropAsync(proposal);
        try
        {
            if (Model.Apply(proposal.Apply, proposal.Text))
            {
                await Changed.InvokeAsync();
            }
        }
        catch (ArgumentException exception)
        {
            _problem = exception.Message;
        }
    }
}
