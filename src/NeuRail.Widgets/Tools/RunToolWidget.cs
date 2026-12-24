using System.Text.Json;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tools;

/// <summary>
/// Runs one of the workspace's tools, a PowerShell or Python script an administrator added on the Tools page (R1.37,
/// DEC-033), through <see cref="IToolRunner"/>, which applies every safeguard. The tool's declared inputs arrive as
/// named links on <see cref="Inputs"/> ("+ input", one name per declared input); a single unnamed link fills a tool
/// with one input. <see cref="Result"/> is the output chosen in <see cref="Output"/>, or all outputs as a JSON object.
/// </summary>
[Widget(TypeId, "Run Tool", "Tools", Icon = "Terminal", Keywords = "script, powershell, python, command, code, execute",
    Description = "Runs a PowerShell or Python tool from the Tools page with the inputs linked to it, and passes on its output.")]
public sealed class RunToolWidget : WidgetBase
{
    /// <summary>The widget's type id, for the server's checks that know which workflows run a tool.</summary>
    public const string TypeId = "flowchemy.run-tool";

    /// <summary>The tool's inputs, one named link per declared input.</summary>
    [Input("Inputs", Required = false, Multiple = true, Description = "One named input per input the tool declares; picking a tool adds them.")]
    public Input<string> Inputs { get; } = new();

    /// <summary>The chosen output, or all outputs as a JSON object.</summary>
    [Output("Result", Description = "The tool's output chosen in Output, or all of its outputs as a JSON object.")]
    public Output<string> Result { get; } = new();

    /// <summary>The tool, by name.</summary>
    [Property("Tool", Required = true, Description = "A tool from the Tools page. The first run in a project asks you to confirm it.")]
    public ToolRef Tool { get; set; }

    /// <summary>The declared output passed on as <see cref="Result"/>; empty for the only one, or all as JSON.</summary>
    [Property("Output", Placeholder = "e.g. words",
        Description = "Which of the tool's outputs to pass on. Leave it empty for its only output, or for all of them as a JSON object.")]
    public string Output { get; set; } = string.Empty;

    /// <inheritdoc />
    /// <remarks>Always: NeuRail can't see what a script does, so it runs each time.</remarks>
    public override bool ActsOutsideRun => true;

    /// <inheritdoc />
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var inputs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in context.GetNamed(Inputs))
        {
            inputs[name] = value;
        }

        // A link without a name: the tool's only input, or its first. The runner ignores names the tool doesn't declare.
        var unnamed = context.GetAll(Inputs);
        if (inputs.Count == 0 && unnamed.Count > 0)
        {
            inputs[string.Empty] = string.Join("\n\n", unnamed);
        }

        var result = await context.Services.GetRequiredService<IToolRunner>()
            .RunAsync(new ToolRunRequest(Tool, inputs, context.Run), cancellationToken);
        if (!result.Succeeded)
        {
            throw new WidgetException(result.Message ?? $"The tool {Tool.Name} failed.", result.Recommendation);
        }

        context.Set(Result, Choose(result.Outputs));
    }

    private string Choose(IReadOnlyDictionary<string, string> outputs)
    {
        var wanted = Output.Trim();
        if (wanted.Length > 0)
        {
            return outputs.FirstOrDefault(pair => string.Equals(pair.Key, wanted, StringComparison.OrdinalIgnoreCase)) is { Key: not null } found
                ? found.Value
                : throw new WidgetException(
                    $"The tool {Tool.Name} has no output named \"{wanted}\".",
                    outputs.Count == 0 ? "Clear Output: this tool declares no outputs." : $"Use one of: {string.Join(", ", outputs.Keys)}.");
        }

        return outputs.Count switch
        {
            0 => string.Empty,
            1 => outputs.First().Value,
            _ => JsonSerializer.Serialize(outputs),
        };
    }
}
