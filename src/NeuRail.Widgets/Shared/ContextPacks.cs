using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Shared;

/// <summary>
/// The context pack a model widget sends (spec §5.6), traced the same way wherever a Hub's agent answers: every lowered
/// sensitivity label first (FCH7601, which can't be suppressed), then the pack itself for the Step Inspector.
/// </summary>
internal static class ContextPacks
{
    /// <summary>Builds the pack for a question and traces it.</summary>
    /// <param name="context">The run context.</param>
    /// <param name="ontology">The ontology.</param>
    /// <param name="question">The question or prompt.</param>
    /// <returns>The pack.</returns>
    public static OntologyContextPack Build(IWidgetContext context, OntologyDocument ontology, string question) =>
        Build(context, ontology, OntologyContextPackBuilder.Touched(ontology, question));

    /// <summary>Builds the pack of the things a widget can read (R9.2) and traces it.</summary>
    /// <param name="context">The run context.</param>
    /// <param name="ontology">The ontology.</param>
    /// <param name="things">The things the model may be told of.</param>
    /// <returns>The pack.</returns>
    public static OntologyContextPack Build(IWidgetContext context, OntologyDocument ontology, IReadOnlyCollection<string> things)
    {
        foreach (var lowered in OntologyValidator.Default.Validate(ontology)
            .Where(issue => issue.Code is IssueCodes.SensitivityLowered or IssueCodes.SensitivityLoweredWithoutReason))
        {
            context.RaiseTrace(TraceEntry.Create(TraceKind.Warning, $"{lowered.Code}: {lowered.Message}"));
        }

        var pack = OntologyContextPackBuilder.Build(ontology, things);
        context.RaiseTrace(TraceEntry.Create(
            TraceKind.Info,
            $"Context pack: {pack.Things.Count} things, {pack.Links.Count} links{(pack.Truncated ? ", cut to fit" : string.Empty)}.",
            new Dictionary<string, string> { ["pack"] = pack.Text }));
        return pack;
    }
}
