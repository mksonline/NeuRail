using NeuRail.Core.Model;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Serialization;

/// <summary>The result of <see cref="WorkflowSerializer.Read"/>.</summary>
/// <param name="Workflow">The workflow, or <see langword="null"/> when the text has errors.</param>
/// <param name="Issues">Every error and warning found, with its path.</param>
public sealed record WorkflowReadResult(WorkflowDocument? Workflow, IReadOnlyList<ValidationIssue> Issues)
{
    /// <summary>Gets whether the workflow was read, that is, the text has no errors.</summary>
    public bool Succeeded => Workflow is not null;

    /// <summary>
    /// The agents the upgrade of older widgets made of their own model settings (DEC-172), which the workflow now names.
    /// Whoever stores the upgraded workflow adds them to the project's agents; empty when nothing was made.
    /// </summary>
    public IReadOnlyList<AgentDefinition> Agents { get; init; } = [];
}
