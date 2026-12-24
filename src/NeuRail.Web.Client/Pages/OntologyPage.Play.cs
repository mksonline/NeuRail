using MudBlazor;
using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Ontologies;

namespace NeuRail.Web.Client.Pages;

/// <content>What the graph and the panel share beyond the document: suggestions and typed proposals to answer, the question being tried, the focus on one thing, and a detail being dragged.</content>
public sealed partial class OntologyPage
{
    private const string Told = "tell:";

    private OntologyBar? _bar;
    private QuestionPreview? _preview;
    private string? _focus;
    private DraggedDetail? _dragged;
    private IReadOnlyList<OntologyProposal> _proposals = [];

    private Task EndQuestionAsync() => _bar?.EndQuestionAsync() ?? Task.CompletedTask;

    // A question takes the panel when it starts; what is selected while it is tried shows as always.
    private void OnPreviewed(QuestionPreview? preview)
    {
        if (_preview is null && preview is not null)
        {
            Selection = OntologySelection.Whole;
        }

        _preview = preview;
    }

    private void OnProposed(IReadOnlyList<OntologyProposal> proposals)
    {
        _proposals = proposals;
        OnChecked();
    }

    private async Task FocusAsync(string? thing)
    {
        _focus = thing;
        if (thing is not null && _graph is not null)
        {
            await _graph.FrameAsync(thing);
        }
    }

    private async Task AnswerAsync(GraphAnswer answer)
    {
        if (answer.Key.StartsWith(Told, StringComparison.Ordinal))
        {
            if (_bar is not null && Guid.TryParse(answer.Key.AsSpan(Told.Length), out var proposal))
            {
                await _bar.AnswerAsync(proposal, answer.Yes);
            }
        }
        else if (OntologySuggestions.Open(Report, Model.Layout, Model.Document).FirstOrDefault(each => each.Key == answer.Key) is { } suggestion)
        {
            if (answer.Yes)
            {
                Accept([suggestion], OntologySuggestions.What(suggestion));
            }
            else
            {
                Model.Place(Model.Layout.Dismiss(Model.Document is { } document ? OntologySuggestions.KeyOf(suggestion, document) : suggestion.Key), $"Dismiss: {OntologySuggestions.What(suggestion)}");
                OnChecked();
            }
        }
    }

    private void AcceptAll()
    {
        var open = OntologySuggestions.Open(Report, Model.Layout, Model.Document);
        Accept(open, $"Accept {OntologyGraph.Count(open.Count, "suggestion")}");
    }

    // One step, however many it takes in. A new thing goes where its dashed circle was and keeps the count it was suggested with.
    private void Accept(IReadOnlyList<OntologySuggestion> suggestions, string what)
    {
        if (Busy || suggestions.Count == 0 || Model.Document is not { } before || _checked is not { } found)
        {
            return;
        }

        var places = Picture.Graph?.Guesses.Where(guess => guess.Node is not null).ToDictionary(guess => guess.Key) ?? [];
        var made = new List<(string Thing, OntologySuggestion From)>();
        OntologySelection? select = null;
        try
        {
            var done = Model.Apply(
                document => suggestions.Where(each => OntologySuggestions.Stands(each, before, found.Document)).Aggregate(document, (now, each) =>
                {
                    // Accepting one can settle another, such as two links that need the same ID.
                    if (!OntologySuggestions.Stands(each, now, found.Document))
                    {
                        return now;
                    }

                    (now, var selection) = OntologySuggestions.Accept(now, each);
                    select ??= selection;
                    if (each.Kind == OntologySuggestionKind.ThingFromColumn)
                    {
                        made.Add((selection.Thing!, each));
                    }

                    return now;
                }),
                what,
                layout => made.Where(each => places.ContainsKey(each.From.Key))
                    .Aggregate(layout, (so, each) => so.With(each.Thing, new ThingPlace(places[each.From.Key].X, places[each.From.Key].Y, so.Things.Count % ThingColours.Count))));
            if (!done)
            {
                return;
            }
        }
        catch (ArgumentException exception)
        {
            Snackbar.Add(exception.Message, Severity.Warning);
            return;
        }

        _checked = made.Aggregate(found, (so, each) => so.Counted(each.Thing, OntologyNames.ColumnOf(each.From.Detail, before.SlotOf(each.From.Thing, each.From.Detail)!), each.From.Distinct));

        // One answer shows what it made; all at once stay on the overview, with what is left to do.
        OnChecked(suggestions.Count == 1 ? select : null);
    }
}
