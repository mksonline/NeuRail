using Flowchemy.Core.Widgets;

namespace Flowchemy.Core.Services;

/// <summary>
/// Runs a workspace tool (R1.37, DEC-033) as a separate process under the server's safeguards: tools must be turned on,
/// each run has a time limit, an output size limit, a working folder of its own and no network unless the tool allows
/// it, and every run is audited. Widgets get it from <see cref="IWidgetContext.Services"/>; they never start processes.
/// </summary>
public interface IToolRunner
{
    /// <summary>Runs a tool with the given input values.</summary>
    /// <param name="request">The tool, its inputs and the run it belongs to.</param>
    /// <param name="cancellationToken">Cancels the run; the process tree is killed.</param>
    /// <returns>The tool's outputs, or why it failed.</returns>
    /// <exception cref="WidgetException">The tool doesn't exist, tools are off, or the run isn't allowed.</exception>
    Task<ToolRunResult> RunAsync(ToolRunRequest request, CancellationToken cancellationToken);
}

/// <summary>What to run: a tool by name, the values of its declared inputs, and the run that asks.</summary>
/// <param name="Tool">The tool.</param>
/// <param name="Inputs">The value of each declared input, by its name; passed to the tool as a JSON object on standard input.</param>
/// <param name="Run">The run, for the audit entry and the project's confirmation.</param>
public sealed record ToolRunRequest(ToolRef Tool, IReadOnlyDictionary<string, string> Inputs, RunInfo Run);

/// <summary>A finished tool run.</summary>
/// <param name="Succeeded">Whether the process exited with code 0 within its limits.</param>
/// <param name="Outputs">The value of each declared output, by its name; empty when the run failed.</param>
/// <param name="Message">Why the run failed, for the user; <see langword="null"/> on success.</param>
/// <param name="Recommendation">What to do about the failure.</param>
public sealed record ToolRunResult(bool Succeeded, IReadOnlyDictionary<string, string> Outputs, string? Message = null, string? Recommendation = null);
