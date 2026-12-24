using NeuRail.Core.Widgets;

namespace NeuRail.Core.Services;

/// <summary>
/// Tells a widget what a workspace tool is for, so it can offer it to a model (R7.3, DEC-139). Beside
/// <see cref="IToolRunner"/>, which runs it, and with the same rule: only a tool the project confirmed, as it is now.
/// Widgets get it from <see cref="IWidgetContext.Services"/>.
/// </summary>
public interface IToolCatalog
{
    /// <summary>Describes a tool.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>Its name, description, inputs, whether it only reads and whether it may use the network; never its script, keys or outputs.</returns>
    /// <exception cref="WidgetException">Tools are off, the tool doesn't exist, or the project hasn't confirmed it as it is now.</exception>
    Task<ToolDescription> DescribeAsync(ToolRef tool, CancellationToken cancellationToken);
}

/// <summary>What a tool is for and what it takes, from <see cref="IToolCatalog"/>.</summary>
public sealed record ToolDescription
{
    /// <summary>The tool's name, spelled as on the Tools page.</summary>
    public required string Name { get; init; }

    /// <summary>What it does, in the administrator's words; empty when they wrote nothing.</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>The inputs it declares, in order. Every value is text.</summary>
    public IReadOnlyList<ToolInput> Inputs { get; init; } = [];

    /// <summary>Whether an administrator says it changes nothing. Otherwise treat it as changing something.</summary>
    public bool OnlyReads { get; init; }

    /// <summary>
    /// Whether it may use the network: it has the permission, or this server can't keep it off. A description that doesn't
    /// say counts as yes, so an approval never promises less than can happen.
    /// </summary>
    public bool MayUseNetwork { get; init; } = true;
}

/// <summary>One declared input of a tool.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Description">What it is, or <see langword="null"/>.</param>
public sealed record ToolInput(string Name, string? Description = null);
