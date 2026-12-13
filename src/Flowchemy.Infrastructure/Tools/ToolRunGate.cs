namespace Flowchemy.Infrastructure.Tools;

/// <summary>
/// The tools one request may run, as confirmed (DEC-033): the run endpoint lists the tools the project confirmed, with
/// the hash it confirmed, and the Tools page's Test run lists the one tool it tests. <see cref="ToolRunner"/> refuses any
/// other tool, and a tool whose script changed since, so nothing runs that wasn't confirmed as it is. Scoped to the request.
/// </summary>
public sealed class ToolRunGate
{
    private readonly Dictionary<Guid, string> _allowed = [];

    /// <summary>Allows a tool, as it was when its hash was confirmed.</summary>
    /// <param name="toolId">The tool.</param>
    /// <param name="scriptHash">The confirmed hash.</param>
    public void Allow(Guid toolId, string scriptHash) => _allowed[toolId] = scriptHash;

    /// <summary>Whether a tool, as it is now, may run in this request.</summary>
    /// <param name="toolId">The tool.</param>
    /// <param name="scriptHash">Its current hash.</param>
    /// <returns>Whether it was allowed with this hash.</returns>
    public bool IsAllowed(Guid toolId, string scriptHash) => _allowed.TryGetValue(toolId, out var allowed) && string.Equals(allowed, scriptHash, StringComparison.Ordinal);
}
