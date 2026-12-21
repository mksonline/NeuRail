using Microsoft.AspNetCore.Components.Web;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Ontologies;

/// <content>Edit by typing: the command line and the changes it proposes.</content>
public sealed partial class OntologyMapView
{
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
            _commandProblem = null;
            return;
        }

        if (string.IsNullOrWhiteSpace(Helper))
        {
            _commandProblem = problem;
            return;
        }

        // The helper only rewrites the sentence into the fixed grammar; each line is read by the grammar again.
        try
        {
            var reply = await Ontologies.InterpretOntologyAsync(OntologyId, new OntologyInterpretDto(sentence, Helper, [.. Document.Classes.Keys.Take(100)]), CancellationToken.None);
            var understood = reply.Lines.Select(line => OntologyCommands.Parse(line, Document).Proposal).OfType<OntologyProposal>().ToList();
            _proposals.AddRange(understood);
            _commandProblem = understood.Count == 0 ? "The helper model didn't find a change in that sentence." : null;
            _command = understood.Count == 0 ? _command : null;
        }
        catch (ApiException exception)
        {
            _commandProblem = Message(exception);
        }
    }

    private async Task ApplyProposal(OntologyProposal proposal)
    {
        _proposals.Remove(proposal);
        await EditAsync(proposal.Apply, proposal.Text);
    }
}
