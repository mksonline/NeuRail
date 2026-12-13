using Flowchemy.Core.Validation;

namespace Flowchemy.Web.Client.Api;

/// <summary>One issue Check found.</summary>
/// <param name="WidgetId">The widget it is about, or <see langword="null"/> for the whole workflow.</param>
/// <param name="Issue">The issue.</param>
public sealed record CheckIssueDto(string? WidgetId, ValidationIssue Issue);
