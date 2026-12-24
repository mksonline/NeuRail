using NeuRail.Core.Services;
using NeuRail.Core.Widgets;

namespace NeuRail.TestKit;

/// <summary>
/// The Tools page for tests: the tools a test adds, as the project confirmed them, and what ran with which inputs. A tool
/// that wasn't added doesn't exist; no script runs.
/// </summary>
public sealed class FakeToolbox : IToolCatalog, IToolRunner
{
    private readonly Dictionary<string, ToolDescription> _tools = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every run, in order.</summary>
    public List<ToolRunRequest> Ran { get; } = [];

    /// <summary>What a run gives; by default <c>ok</c>.</summary>
    public Func<ToolRunRequest, ToolRunResult> OnRun { get; set; } = _ => Gives("ok");

    /// <summary>Adds a tool, or changes the one of that name.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="onlyReads">Whether an administrator says it changes nothing.</param>
    /// <param name="inputs">Its inputs.</param>
    /// <returns>This toolbox.</returns>
    public FakeToolbox Add(string name, bool onlyReads, params string[] inputs) =>
        Add(new ToolDescription { Name = name, Description = $"Does {name}", Inputs = [.. inputs.Select(input => new ToolInput(input))], OnlyReads = onlyReads, MayUseNetwork = false });

    /// <summary>Adds a tool, or changes the one of that name.</summary>
    /// <param name="tool">What the Tools page says of it.</param>
    /// <returns>This toolbox.</returns>
    public FakeToolbox Add(ToolDescription tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        _tools[tool.Name] = tool;
        return this;
    }

    /// <summary>A run that worked and gave one text.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The result.</returns>
    public static ToolRunResult Gives(string text) => new(true, new Dictionary<string, string> { ["result"] = text });

    /// <inheritdoc />
    public Task<ToolDescription> DescribeAsync(ToolRef tool, CancellationToken cancellationToken) => _tools.TryGetValue(tool.Name, out var found)
        ? Task.FromResult(found)
        : throw new WidgetException($"The tool {tool.Name} doesn't exist in this workspace.", "Pick a tool from the Tools page.");

    /// <inheritdoc />
    public Task<ToolRunResult> RunAsync(ToolRunRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        Ran.Add(request);
        return Task.FromResult(OnRun(request));
    }
}
