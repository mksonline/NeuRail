namespace NeuRail.Core.Services;

/// <summary>
/// The run inputs the run panel collected for the workflow's Variables widgets (R2.15, DEC-074), by name. Widgets read it
/// through <c>IWidgetContext.Services</c>; a run that got no inputs has an empty set.
/// </summary>
public interface IRunInputs
{
    /// <summary>The values by input name, as text; names compare ignoring case, like variables.</summary>
    IReadOnlyDictionary<string, string> Values { get; }
}
