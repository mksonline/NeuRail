namespace NeuRail.Web.Client.Api;

/// <summary>
/// What an accepted run waits for before it starts (R8.17), as the server names it, and the two headers a run's stream
/// starts with: the run's id, so it can be stopped before its first event, and what it waits for, if anything.
/// </summary>
public static class RunWaits
{
    /// <summary>The header of a run stream with the run's id.</summary>
    public const string RunIdHeader = "NeuRail-Run-Id";

    /// <summary>The header of a run stream with what the run waits for; absent when it started at once.</summary>
    public const string WaitsHeader = "NeuRail-Run-Waits";

    /// <summary>The caller has as many runs running as one person may.</summary>
    public const string User = "user";

    /// <summary>The workspace has as many runs running as it may.</summary>
    public const string Workspace = "workspace";

    /// <summary>The server runs as many runs as it takes.</summary>
    public const string Server = "server";

    /// <summary>The caller has as many runs that may wait for them as one person may: runs that stop at breakpoints or may ask.</summary>
    public const string UserControlled = "user-controlled";

    /// <summary>The workspace has as many such runs as it may.</summary>
    public const string WorkspaceControlled = "workspace-controlled";

    /// <summary>The server has as many such runs as it takes.</summary>
    public const string ServerControlled = "server-controlled";

    /// <summary>What a run's stream said before its first event.</summary>
    /// <param name="RunId">The run's id.</param>
    /// <param name="Waits">What the run waits for before it starts, one of the values above; <see langword="null"/> when it started at once.</param>
    public sealed record Accepted(string RunId, string? Waits);

    /// <summary>What a waiting run waits for, in words.</summary>
    /// <param name="waits">One of the values above; anything else reads as the server's.</param>
    /// <returns>A sentence such as <c>You have as many runs going as one person may. It starts when one of them ends.</c></returns>
    public static string Text(string? waits) => waits switch
    {
        User => "You have as many runs going as one person may. It starts when one of them ends.",
        Workspace => "Your workspace has as many runs going as it may. It starts when one of them ends.",
        UserControlled => "You have as many runs open that may wait for you as one person may. It starts when one of them ends.",
        WorkspaceControlled => "Your workspace has as many runs open that may wait for somebody as it may. It starts when one of them ends.",
        ServerControlled => "The server has as many runs open that may wait for somebody as it takes. It starts when one of them ends.",
        _ => "The server runs as many runs as it takes. It starts when one of them ends.",
    };
}
