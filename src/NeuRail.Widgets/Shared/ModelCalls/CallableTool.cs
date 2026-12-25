using System.Text.Json;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Shared.ModelCalls;

/// <summary>A tool of the Tools page that a model may call. <see cref="IToolRunner"/> runs it, with every safeguard.</summary>
internal sealed class CallableTool : IModelCallable
{
    private readonly ToolDescription _tool;
    private readonly IToolCatalog _catalog;
    private readonly IToolRunner _runner;
    private readonly RunInfo _run;

    private CallableTool(ToolDescription tool, IToolCatalog catalog, IToolRunner runner, RunInfo run) => (_tool, _catalog, _runner, _run) = (tool, catalog, runner, run);

    /// <inheritdoc />
    public string Name => _tool.Name;

    /// <inheritdoc />
    public string Description => _tool.Description;

    /// <inheritdoc />
    public IReadOnlyList<ToolInput> Inputs => _tool.Inputs;

    /// <inheritdoc />
    public bool OnlyReads => _tool.OnlyReads;

    /// <inheritdoc />
    public bool MayUseNetwork => _tool.MayUseNetwork;

    /// <summary>Looks up a tool the project confirmed.</summary>
    /// <param name="tool">The tool, from the widget's own settings; never a name a model gave.</param>
    /// <param name="context">The run context.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The tool.</returns>
    /// <exception cref="WidgetException">It may not be used; the message says why.</exception>
    public static async Task<CallableTool> FindAsync(ToolRef tool, IWidgetContext context, CancellationToken cancellationToken) => new(
        await context.Services.GetRequiredService<IToolCatalog>().DescribeAsync(tool, cancellationToken),
        context.Services.GetRequiredService<IToolCatalog>(),
        context.Services.GetRequiredService<IToolRunner>(),
        context.Run);

    /// <inheritdoc />
    /// <remarks>
    /// The user may have taken minutes to allow the call. The runner refuses a script that changed since the project
    /// confirmed it, but what a tool says about itself isn't part of that, so it is compared here with what was shown.
    /// </remarks>
    public async Task<ModelCallResult> CallAsync(IReadOnlyDictionary<string, string> inputs, CancellationToken cancellationToken)
    {
        var now = await _catalog.DescribeAsync(new ToolRef(Name), cancellationToken);
        if (now with { Inputs = _tool.Inputs } != _tool || !now.Inputs.SequenceEqual(_tool.Inputs))
        {
            return ModelCallResult.Error($"The tool {Name} was changed while the step ran, so it was not called.", "Run the workflow again.");
        }

        var result = await _runner.RunAsync(new ToolRunRequest(new ToolRef(Name), inputs, _run), cancellationToken);
        return result.Succeeded
            ? new ModelCallResult(Text(result.Outputs))
            : ModelCallResult.Error(result.Message ?? $"The tool {Name} failed.", result.Recommendation);
    }

    /// <summary>A tool's outputs as one text: nothing, its only output, or all of them as a JSON object.</summary>
    /// <param name="outputs">The outputs, by name.</param>
    /// <returns>The text.</returns>
    public static string Text(IReadOnlyDictionary<string, string> outputs) => outputs.Count switch
    {
        0 => string.Empty,
        1 => outputs.First().Value,
        _ => JsonSerializer.Serialize(outputs),
    };
}
