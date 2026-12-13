using System.Globalization;
using System.Text.Json;
using Flowchemy.Core.Services;
using Flowchemy.Infrastructure.ApiKeys;
using Flowchemy.Infrastructure.Audit;
using Flowchemy.Infrastructure.Data;
using Flowchemy.Infrastructure.Readiness;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Flowchemy.Infrastructure.Tools;

/// <summary>
/// Runs the workspace's tools for Run Tool (R1.37, Q14, DEC-033), with every safeguard: tools are off unless the
/// administrator turns them on; only a tool the project confirmed, as it is now, runs (<see cref="ToolRunGate"/>); a tool
/// without network permission runs only where the network can be cut, unless the administrator opts out; the script runs in
/// <see cref="ToolProcess"/>; API keys reach only the variables the tool declares, and never its outputs or messages; and
/// every run is audited with the tool, the run and the outcome, never the inputs or outputs.
/// </summary>
public sealed partial class ToolRunner(
    FlowchemyDbContext db,
    ToolRunGate gate,
    EnvironmentDetector environment,
    ApiKeyUsage apiKeys,
    AuditLog audit,
    IOptions<ToolOptions> options,
    ILogger<ToolRunner> logger) : IToolRunner
{
    /// <summary>What hides an API key's value wherever a tool prints it.</summary>
    public const string Hidden = "[hidden]";

    /// <inheritdoc/>
    public async Task<ToolRunResult> RunAsync(ToolRunRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var settings = options.Value;
        if (!settings.Enabled)
        {
            return Failed("Tools are turned off on this server.", "The administrator turns them on with the setting Flowchemy:Tools:Enabled.");
        }

        var tool = await db.Tools.AsNoTracking().FirstOrDefaultAsync(row => row.Name == request.Tool.Name, cancellationToken).ConfigureAwait(false);
        if (tool is null)
        {
            return Failed($"The tool {request.Tool.Name} doesn't exist in this workspace.", "Pick a tool from the Tools page, or ask an administrator to add it.");
        }

        if (!gate.IsAllowed(tool.Id, ToolDeclarations.Hash(tool)))
        {
            return Failed($"The tool {tool.Name} isn't confirmed for this project as it is now.", "Run the workflow from the editor and confirm the tool when Flowchemy asks.");
        }

        var interpreter = await environment.FindAsync(tool.Language == ToolLanguage.Python ? EnvironmentDetector.Python : EnvironmentDetector.PowerShell, cancellationToken).ConfigureAwait(false);
        if (interpreter is not { Found: true, ExecutablePath: { } interpreterPath })
        {
            var component = EnvironmentDetector.Components.First(item => item.Id == (tool.Language == ToolLanguage.Python ? EnvironmentDetector.Python : EnvironmentDetector.PowerShell));
            return Failed($"The tool {tool.Name} needs {component.Name}, and this server doesn't have it.", component.Install);
        }

        string? isolation = null;
        if (!tool.AllowNetwork)
        {
            var found = await environment.FindAsync(EnvironmentDetector.NetworkIsolation, cancellationToken).ConfigureAwait(false);
            isolation = found is { Found: true } ? found.ExecutablePath : null;
            if (isolation is null && !settings.AllowWithoutNetworkIsolation)
            {
                return Failed(
                    $"The tool {tool.Name} has no network permission, and this server can't keep it off the network.",
                    "The administrator can allow tools without network isolation with Flowchemy:Tools:AllowWithoutNetworkIsolation (see the Environment page).");
            }
        }

        var variables = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (variable, keyName) in ToolDeclarations.ReadEnvironment(tool.Environment))
        {
            var key = await apiKeys.UseForToolAsync(keyName, $"tool {tool.Name}.{variable}", cancellationToken).ConfigureAwait(false);
            if (key.Value is null)
            {
                return key.Exists
                    ? Failed($"The tool {tool.Name} can't have its API key: {key.Message}", key.Recommendation)
                    : Failed($"The tool {tool.Name} uses the API key {keyName}, which doesn't exist.", "Add the key on the API Keys page, or change the tool.");
            }

            variables[variable] = key.Value;
        }

        var input = JsonSerializer.Serialize(Inputs(ToolDeclarations.ReadPorts(tool.Inputs), request.Inputs));
        var start = new ToolProcessStart(
            tool.Language, interpreterPath, tool.Script, input, variables, TimeSpan.FromSeconds(Math.Clamp(tool.TimeoutSeconds, 1, Tool.MaxTimeoutSeconds)),
            settings.MaxOutputBytes, settings.MaxErrorCharacters, isolation, settings.WorkFolder);

        ToolProcessResult ended;
        try
        {
            ended = await ToolProcess.RunAsync(start, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            LogStartFailed(logger, exception, tool.Id);
            await AuditAsync(request, tool, "didn't start").ConfigureAwait(false);
            return Failed($"The tool {tool.Name} didn't start.", "Check the Environment page; the server log has the details.");
        }
        catch (OperationCanceledException)
        {
            await AuditAsync(request, tool, "cancelled").ConfigureAwait(false);
            throw;
        }

        var result = Outcome(tool, ended, variables.Values);
        await AuditAsync(request, tool, result.Succeeded ? $"succeeded in {ended.Duration.TotalSeconds:0.0} s" : Reason(ended)).ConfigureAwait(false);
        return result;
    }

    /// <summary>Turns how the process ended into the run's result, with API key values hidden.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="ended">How its process ended.</param>
    /// <param name="secrets">The API key values it had.</param>
    /// <returns>The result.</returns>
    internal static ToolRunResult Outcome(Tool tool, ToolProcessResult ended, IEnumerable<string> secrets)
    {
        var hide = secrets.Where(secret => secret.Length > 0).OrderByDescending(secret => secret.Length).ToList();
        string Clean(string text) => hide.Aggregate(text, (current, secret) => current.Replace(secret, Hidden, StringComparison.Ordinal));
        if (ended.TimedOut)
        {
            return Failed($"The tool {tool.Name} took longer than its limit of {tool.TimeoutSeconds} seconds, so Flowchemy stopped it.", "Make the script faster, or raise its time limit on the Tools page.");
        }

        if (ended.OutputTooLarge)
        {
            return Failed($"The tool {tool.Name} printed more than Flowchemy keeps, so Flowchemy stopped it.", "Print less, or save large results to a file in a document store.");
        }

        if (ended.ExitCode != 0)
        {
            var detail = Clean(ended.Error.Trim());
            return Failed(
                $"The tool {tool.Name} stopped with exit code {ended.ExitCode.ToString(CultureInfo.InvariantCulture)}{(detail.Length == 0 ? "." : $": {detail}")}",
                "Fix the script on the Tools page and try it with Test run.");
        }

        var outputs = ToolDeclarations.ReadPorts(tool.Outputs);
        var printed = Clean(ended.Output).Trim();
        if (outputs.Count == 0)
        {
            return new ToolRunResult(true, new Dictionary<string, string>());
        }

        if (outputs.Count == 1)
        {
            return new ToolRunResult(true, new Dictionary<string, string> { [outputs[0].Name] = printed });
        }

        try
        {
            using var document = JsonDocument.Parse(printed.Length == 0 ? "{}" : printed);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new JsonException();
            }

            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var output in outputs)
            {
                var property = document.RootElement.EnumerateObject().FirstOrDefault(item => string.Equals(item.Name, output.Name, StringComparison.OrdinalIgnoreCase));
                values[output.Name] = property.Value.ValueKind switch
                {
                    JsonValueKind.Undefined or JsonValueKind.Null => string.Empty,
                    JsonValueKind.String => property.Value.GetString() ?? string.Empty,
                    _ => property.Value.GetRawText(),
                };
            }

            return new ToolRunResult(true, values);
        }
        catch (JsonException)
        {
            return Failed(
                $"The tool {tool.Name} declares several outputs, so it should print one JSON object with them ({string.Join(", ", outputs.Select(output => output.Name))}).",
                "Print the outputs as a JSON object, such as {\"" + outputs[0].Name + "\": \"...\"}.");
        }
    }

    /// <summary>
    /// The JSON object a script reads: one value per declared input, ignoring case, empty when not given. A value without
    /// a name (an unnamed link) fills the first declared input that has none. Names the tool doesn't declare are dropped.
    /// </summary>
    /// <param name="declared">The tool's inputs.</param>
    /// <param name="given">The values the widget received.</param>
    /// <returns>The values by declared name.</returns>
    internal static Dictionary<string, string> Inputs(IReadOnlyList<ToolPort> declared, IReadOnlyDictionary<string, string> given)
    {
        string? Given(string name) => given.FirstOrDefault(pair => string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
        var values = declared.ToDictionary(port => port.Name, port => Given(port.Name), StringComparer.Ordinal);
        if (given.TryGetValue(string.Empty, out var unnamed) && declared.FirstOrDefault(port => values[port.Name] is null) is { } first)
        {
            values[first.Name] = unnamed;
        }

        return values.ToDictionary(pair => pair.Key, pair => pair.Value ?? string.Empty, StringComparer.Ordinal);
    }

    private static string Reason(ToolProcessResult ended) =>
        ended.TimedOut ? "timed out" : ended.OutputTooLarge ? "output too large" : ended.ExitCode != 0 ? $"exit code {ended.ExitCode.ToString(CultureInfo.InvariantCulture)}" : "unreadable output";

    private static ToolRunResult Failed(string message, string? recommendation) => new(false, new Dictionary<string, string>(), message, recommendation);

    // Audited even when the run is cancelled, so every started process leaves an entry.
    private Task AuditAsync(ToolRunRequest request, Tool tool, string outcome) =>
        audit.WriteAsync(
            new AuditEntry(AuditEventTypes.ToolRun, WorkspaceId: tool.WorkspaceId, Subject: $"{tool.Name} ({tool.Id}) in run {request.Run.RunId}, widget {request.Run.WidgetId}: {outcome}"),
            CancellationToken.None);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Tool {ToolId} didn't start.")]
    private static partial void LogStartFailed(ILogger logger, Exception exception, Guid toolId);
}
