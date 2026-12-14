using NeuRail.Core.Model;

namespace NeuRail.Web.Client.Api;

/// <summary>A run of the workflow open in the editor, unsaved changes included (R1.29, R1.53).</summary>
/// <param name="Document">The whole workflow; its id must match the address.</param>
/// <param name="UseCache">Whether steps whose inputs and properties haven't changed reuse their cached outputs.</param>
/// <param name="TargetWidgetId">"Run this step": the widget to run again with what it depends on; <see langword="null"/> runs everything.</param>
public sealed record RunRequestDto(WorkflowDocument Document, bool UseCache = true, string? TargetWidgetId = null);
