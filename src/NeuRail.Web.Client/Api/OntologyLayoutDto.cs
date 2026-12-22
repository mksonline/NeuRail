namespace NeuRail.Web.Client.Api;

/// <summary>An ontology's saved picture to keep, as <see cref="OntologyLayout.Write"/> gives it.</summary>
/// <param name="Layout">The picture's JSON.</param>
public sealed record OntologyLayoutDto(string Layout);
