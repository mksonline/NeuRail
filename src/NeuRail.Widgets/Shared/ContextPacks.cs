using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Shared;

/// <summary>
/// The context pack a model widget sends (spec §5.6), traced the same way by Chat and LLM Chat: every lowered
/// sensitivity label first (FCH7601, which can't be suppressed), then the pack itself for the Step Inspector.
/// </summary>
internal static class ContextPacks
{
    /// <summary>Builds the pack for a question and traces it.</summary>
    /// <param name="context">The run context.</param>
    /// <param name="ontology">The ontology.</param>
    /// <param name="question">The question or prompt.</param>
    /// <returns>The pack.</returns>
    public static OntologyContextPack Build(IWidgetContext context, OntologyDocument ontology, string question)
    {
        foreach (var lowered in OntologyValidator.Default.Validate(ontology)
            .Where(issue => issue.Code is IssueCodes.SensitivityLowered or IssueCodes.SensitivityLoweredWithoutReason))
        {
            context.RaiseTrace(TraceEntry.Create(TraceKind.Warning, $"{lowered.Code}: {lowered.Message}"));
        }

        var pack = OntologyContextPackBuilder.Build(ontology, question);
        context.RaiseTrace(TraceEntry.Create(
            TraceKind.Info,
            $"Context pack: {pack.Things.Count} things, {pack.Links.Count} links{(pack.Truncated ? ", cut to fit" : string.Empty)}.",
            new Dictionary<string, string> { ["pack"] = pack.Text }));
        return pack;
    }
}
