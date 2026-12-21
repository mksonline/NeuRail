using NeuRail.Core.Variables;

namespace NeuRail.Web.Client.Api;

/// <summary>A variable of the workspace (R1.38, Q18).</summary>
/// <param name="Id">The variable id.</param>
/// <param name="Name">The name, used in widget text as <c>$var:Name</c>.</param>
/// <param name="Kind">Static or runtime.</param>
/// <param name="Value">A static variable's value; <see langword="null"/> for a runtime variable.</param>
/// <param name="Type">The type inferred from a static value; <see langword="null"/> for a runtime variable, whose type comes from what a run assigns.</param>
/// <param name="CreatedAt">When it was created (UTC).</param>
/// <param name="UpdatedAt">When it last changed (UTC).</param>
public sealed record VariableDto(Guid Id, string Name, VariableKind Kind, string? Value, VariableType? Type, DateTime CreatedAt, DateTime UpdatedAt);
