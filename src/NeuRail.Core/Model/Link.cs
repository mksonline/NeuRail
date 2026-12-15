namespace NeuRail.Core.Model;

/// <summary>A link from an output port to an input port, each written as <c>"&lt;widgetId&gt;.&lt;portId&gt;"</c>.</summary>
/// <remarks>
/// An input that takes several links receives their values in the order the links appear in the workflow's
/// <c>links</c> array (DEC-045).
/// </remarks>
/// <param name="From">The output port the value comes from, for example <c>"llm.response"</c>.</param>
/// <param name="To">The input port the value goes to, for example <c>"result.text"</c>.</param>
public sealed record Link(string From, string To)
{
    /// <summary>
    /// The named input this link feeds, one of the names in the target input's <see cref="InputSettings.Names"/>
    /// ("+ input" on the node card); <see langword="null"/> for a plain link.
    /// </summary>
    public string? Name { get; init; }
}
