namespace NeuRail.Web.Client.Api;

/// <summary>The answer to a successful workflow save.</summary>
/// <param name="Version">The new version, to send with the next save.</param>
/// <param name="UpdatedAt">When it was saved (UTC).</param>
public sealed record WorkflowSavedDto(int Version, DateTime UpdatedAt);
