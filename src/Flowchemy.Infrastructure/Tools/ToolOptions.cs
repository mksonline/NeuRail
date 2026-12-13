namespace Flowchemy.Infrastructure.Tools;

/// <summary>
/// The administrator's settings for tools (<c>Flowchemy:Tools</c>, Q14, DEC-033). Tools run code on the server, so
/// they are off until the administrator turns them on here, in configuration, where a signed-in web user can't.
/// </summary>
public sealed class ToolOptions
{
    /// <summary>Whether tools may run at all. Off by default.</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Whether a tool without network permission may run on a machine that can't isolate it from the network (Windows,
    /// or a container whose seccomp profile blocks user namespaces). Off by default: such a tool is refused. The owner's
    /// choice (M7): only the administrator opts in, and the Tools and Environment pages then say the network isn't isolated.
    /// </summary>
    public bool AllowWithoutNetworkIsolation { get; set; }

    /// <summary>The most bytes a run may write to its standard output; more stops it.</summary>
    public int MaxOutputBytes { get; set; } = 1024 * 1024;

    /// <summary>The most characters of a tool's error output kept for its message.</summary>
    public int MaxErrorCharacters { get; set; } = 2000;

    /// <summary>
    /// The folder under which each run gets a working folder of its own. Empty (the default): each run gets a new folder
    /// from the system's temp folder with a random name. A folder set here should be writable only by Flowchemy.
    /// </summary>
    public string? WorkFolder { get; set; }
}
