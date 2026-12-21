namespace NeuRail.Web.Client.Api;

/// <summary>A source to draft suggestions from.</summary>
/// <param name="Name">A database credential's name, or <c>$store:Name</c> for a CSV or Excel file in a store.</param>
/// <param name="Path">For a file: its path inside the store.</param>
public sealed record OntologySourceDto(string Name, string? Path = null);
