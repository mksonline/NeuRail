namespace NeuRail.Web.Client.Api;

/// <summary>A variable's name, kind and value, to create or change it.</summary>
/// <param name="Name">The name (<see cref="NeuRail.Core.References.ReferenceNames"/>).</param>
/// <param name="Kind">Static or runtime.</param>
/// <param name="Value">A static variable's value, at most 4000 characters (empty is allowed); must be <see langword="null"/> for a runtime variable.</param>
public sealed record VariableInputDto(string Name, VariableKind Kind, string? Value);
