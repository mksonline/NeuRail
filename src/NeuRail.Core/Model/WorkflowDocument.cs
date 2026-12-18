namespace NeuRail.Core.Model;

/// <summary>A workflow: a directed acyclic graph of widget instances and the links between their ports.</summary>
public sealed record WorkflowDocument
{
    /// <summary>The id of the workflow every new project starts with.</summary>
    public const string MainId = "main";

    /// <summary>The workflow id, unique in the project (lowercase letters, digits and <c>-</c>, 1 to 64 characters).</summary>
    public required string Id { get; init; }

    /// <summary>The display name of the workflow.</summary>
    public required string Name { get; init; }

    /// <summary>The widget instances on the canvas.</summary>
    public IReadOnlyList<WidgetNode> Widgets { get; init; } = [];

    /// <summary>The links from output ports to input ports.</summary>
    public IReadOnlyList<Link> Links { get; init; } = [];

    /// <summary>
    /// The frames around widgets that run once per item, such as For Each's (DEC-074); <see langword="null"/> when there
    /// are none, so files without frames don't change.
    /// </summary>
    public IReadOnlyList<Frame>? Frames { get; init; }

    /// <summary>The canvas position and zoom when the workflow was saved, if known.</summary>
    public Viewport? Viewport { get; init; }
}
