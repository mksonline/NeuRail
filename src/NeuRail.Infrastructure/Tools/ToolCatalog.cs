using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Readiness;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace NeuRail.Infrastructure.Tools;

/// <summary>
/// The workspace's tools as one request may use them (DEC-033, DEC-139): tools are on, the tool exists in this workspace,
/// and the project confirmed it as it is now (<see cref="ToolRunGate"/>). <see cref="ToolRunner"/> asks here before it runs
/// a tool, and widgets ask here what a tool is for, so both refuse the same tools with the same words.
/// </summary>
/// <param name="db">The workspace-scoped database.</param>
/// <param name="gate">The tools this request may run.</param>
/// <param name="environment">Knows whether this server can keep a tool off the network.</param>
/// <param name="options">The server's tool settings.</param>
public sealed class ToolCatalog(NeuRailDbContext db, ToolRunGate gate, EnvironmentDetector environment, IOptions<ToolOptions> options) : IToolCatalog
{
    private readonly Dictionary<Guid, string?> _described = [];

    /// <inheritdoc />
    public async Task<ToolDescription> DescribeAsync(ToolRef tool, CancellationToken cancellationToken)
    {
        var row = await GetAsync(tool, cancellationToken).ConfigureAwait(false);
        _described[row.Id] = row.Inputs;
        var isolated = await environment.FindAsync(EnvironmentDetector.NetworkIsolation, cancellationToken).ConfigureAwait(false) is { Found: true };
        return new ToolDescription
        {
            Name = row.Name,
            Description = row.Description ?? string.Empty,
            Inputs = [.. ToolDeclarations.ReadPorts(row.Inputs).Select(port => new ToolInput(port.Name, port.Description))],
            OnlyReads = row.OnlyReads,
            MayUseNetwork = row.AllowNetwork || !isolated,
        };
    }

    /// <summary>
    /// Whether a tool still takes the inputs this request was last told of. They aren't part of what the project confirms,
    /// and the runner fills in what is missing, so without this an edit between a question to the user and the run could
    /// send something else than what was shown.
    /// </summary>
    /// <param name="tool">The tool as it is about to run.</param>
    /// <returns><see langword="true"/> when they are the same, or nobody asked what the tool takes.</returns>
    internal bool TakesWhatWasDescribed(Tool tool) => !_described.TryGetValue(tool.Id, out var inputs) || string.Equals(inputs, tool.Inputs, StringComparison.Ordinal);

    /// <summary>Finds a tool this request may use.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The tool as it is now; not tracked.</returns>
    /// <exception cref="WidgetException">It may not be used; the message says why.</exception>
    internal async Task<Tool> GetAsync(ToolRef tool, CancellationToken cancellationToken)
    {
        if (!options.Value.Enabled)
        {
            throw new WidgetException("Tools are turned off on this server.", "Ask an administrator to turn tools on.");
        }

        var row = await db.Tools.AsNoTracking().FirstOrDefaultAsync(each => each.Name == tool.Name, cancellationToken).ConfigureAwait(false)
            ?? throw new WidgetException($"The tool {tool.Name} doesn't exist in this workspace.", "Pick a tool from the Tools page, or ask an administrator to add it.");
        return gate.IsAllowed(row.Id, ToolDeclarations.Hash(row))
            ? row
            : throw new WidgetException($"The tool {row.Name} isn't confirmed for this project as it is now.", "Run the workflow from the editor and confirm the tool when NeuRail asks.");
    }
}
