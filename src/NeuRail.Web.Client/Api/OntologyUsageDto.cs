namespace NeuRail.Web.Client.Api;

/// <summary>The workflows that use an ontology, for the edit warning and the delete refusal.</summary>
/// <param name="Workflows">Each as "Project · Workflow", in name order.</param>
public sealed record OntologyUsageDto(IReadOnlyList<string> Workflows);
