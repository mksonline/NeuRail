using NeuRail.Core.Validation;

namespace NeuRail.Web.Client.Api;

/// <summary>
/// The import report (R1.32): every issue with its code, severity, line, column, path, message and recommendation,
/// and the new project when the import went ahead.
/// </summary>
/// <param name="Project">The new project; <see langword="null"/> when errors blocked the import or warnings await "Import anyway".</param>
/// <param name="Issues">Every issue found, in the order of the import pipeline.</param>
public sealed record ImportResultDto(ProjectDto? Project, IReadOnlyList<ValidationIssue> Issues);
