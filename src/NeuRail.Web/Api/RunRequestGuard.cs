using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.References;
using NeuRail.Core.Services;
using NeuRail.Core.Variables;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Api;

/// <summary>
/// The checks on a run request beyond the workflow itself: the Chat tab's message and history, the one step to run and
/// the run inputs. A request that fails one gets a 400 naming the field.
/// </summary>
internal static class RunRequestGuard
{
    /// <summary>The first problem with the request, or <see langword="null"/> when it may run.</summary>
    /// <param name="input">The request.</param>
    /// <param name="workflow">The workflow it sends, already read and checked.</param>
    /// <param name="catalog">The widget types, to find the Variables widgets' run inputs.</param>
    /// <returns>The field and the message for the 400, or <see langword="null"/>.</returns>
    public static (string Field, string Message)? Problem(RunRequestDto input, WorkflowDocument workflow, IWidgetCatalog catalog)
    {
        if (input.Chat is { } message)
        {
            if (string.IsNullOrWhiteSpace(message.Message) || message.Message.Length > ChatRequestDto.MaxMessageLength)
            {
                return ("chat.message", $"Write a message of at most {ChatRequestDto.MaxMessageLength:N0} characters.");
            }

            var turns = message.History ?? [];
            if (turns.Count > ChatRequestDto.MaxTurns
                || turns.Any(turn => turn is null || turn.Question is null || turn.Answer is null
                    || turn.Question.Length > ChatRequestDto.MaxTurnLength || turn.Answer.Length > ChatRequestDto.MaxTurnLength))
            {
                return ("chat.history", $"Send at most {ChatRequestDto.MaxTurns} earlier turns of at most {ChatRequestDto.MaxTurnLength:N0} characters each.");
            }
        }

        if (input.TargetWidgetId is { } target && !workflow.Widgets.Any(widget => widget.Id == target))
        {
            return ("targetWidgetId", $"The workflow has no widget \"{target}\".");
        }

        if (!Enum.IsDefined(input.Mode))
        {
            return ("mode", "The run mode is final, draft or planPreview.");
        }

        if (input.Sample is { } sample && (!Enum.IsDefined(sample.Strategy) || sample.Selection is null || sample.Problem() is not null))
        {
            return ("sample", sample.Selection is null || !Enum.IsDefined(sample.Strategy) ? "The sample needs a known strategy and a list of parts." : sample.Problem()!);
        }

        return RunInputProblem(input.Inputs, workflow, catalog) is { } inputProblem ? ("inputs", inputProblem) : null;
    }

    // Run inputs (R2.15, DEC-074): few, short, free of references, and each one a Variables widget of the workflow asks
    // for. The types are the widget's to check, where the run shows the failure on the widget.
    private static string? RunInputProblem(IReadOnlyDictionary<string, string>? inputs, WorkflowDocument workflow, IWidgetCatalog catalog)
    {
        if (inputs is null || inputs.Count == 0)
        {
            return null;
        }

        if (inputs.Count > RunInput.MaxInputs)
        {
            return $"Send at most {RunInput.MaxInputs} run inputs.";
        }

        var declared = workflow.Widgets
            .SelectMany(node => catalog.TryGetDescriptor(node.Type, out var descriptor) ? descriptor.RunInputs(node.Properties) : [])
            .DistinctBy(input => input.Name, ReferenceNames.Comparer)
            .ToDictionary(input => input.Name, input => VariableTypes.MaxLengthOf(input.Type), ReferenceNames.Comparer);
        var seen = new HashSet<string>(ReferenceNames.Comparer);
        foreach (var (name, value) in inputs)
        {
            if (!ReferenceNames.IsValid(name) || !seen.Add(name))
            {
                return "Each run input needs a valid name, given once.";
            }

            if (!declared.TryGetValue(name, out var most))
            {
                return $"No Variables widget asks for the run input \"{name}\".";
            }

            if (value is null || value.Length > most || ReferenceSyntax.FindAny(value) is not null)
            {
                return $"The run input \"{name}\" needs a value of at most {most:N0} characters, without references.";
            }
        }

        return null;
    }
}
