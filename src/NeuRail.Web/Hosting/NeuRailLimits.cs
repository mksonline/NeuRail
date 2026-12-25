namespace NeuRail.Web.Hosting;

/// <summary>The limits under the configuration key <c>Flowchemy:Limits</c> (<c>docs/ARCHITECTURE.md</c> §7).</summary>
public sealed class NeuRailLimits
{
    /// <summary>The largest project file to import, in bytes; 5 MB by default.</summary>
    public int ImportBytes { get; set; } = 5 * 1024 * 1024;

    /// <summary>The largest file to upload, in bytes; 20 MB by default.</summary>
    public long UploadBytes { get; set; } = 20 * 1024 * 1024;

    /// <summary>The largest JSON request body, in bytes; 1 MB by default.</summary>
    public long JsonBytes { get; set; } = 1024 * 1024;

    /// <summary>How long one widget may run, in seconds; 120 by default.</summary>
    public int WidgetTimeoutSeconds { get; set; } = 120;

    /// <summary>
    /// How long one widget may run when its model may call the tools it lists, such as an Agent (DEC-142), in seconds;
    /// 600 by default. Waiting for the user's answer doesn't count.
    /// </summary>
    public int ToolLoopTimeoutSeconds { get; set; } = 600;

    /// <summary>
    /// How long a widget of one type may run, in seconds, by type id, such as <c>"flowchemy.agent": 900</c> (DEC-143). A
    /// type named here uses its number in place of the two above. Empty by default; casing doesn't count, as in any
    /// configuration key.
    /// </summary>
    public Dictionary<string, int> WidgetTimeouts { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The most widgets one run may have; 200 by default.</summary>
    public int MaxWidgetsPerRun { get; set; } = 200;

    /// <summary>The most items one For Each may repeat its frame for (R2.17); 1,000 by default.</summary>
    public int MaxItemsPerFrame { get; set; } = 1000;

    /// <summary>The most widget runs one run may have, counting each item's (R2.17); 10,000 by default.</summary>
    public int MaxWidgetRunsPerRun { get; set; } = 10_000;

    /// <summary>How long a run may wait at one breakpoint before it is stopped, or for one answer before it counts as no (R7.7), in minutes (DEC-081, Q2); 15 by default.</summary>
    public int PauseLimitMinutes { get; set; } = 15;

    /// <summary>
    /// How many runs that may wait for a person one user may have running at once (DEC-081, R8.17): runs that stop at
    /// breakpoints, runs with a widget that may ask before it acts (R7.7), and runs paused by command. Each can hold
    /// memory or a model call while it waits. One more waits its turn; 3 by default.
    /// </summary>
    public int MaxControlledRunsPerUser { get; set; } = 3;

    /// <summary>The same for all the users of one workspace together (R8.17); 9 by default.</summary>
    public int MaxControlledRunsPerWorkspace { get; set; } = 9;

    /// <summary>The same for the whole server (R8.17); 18 by default.</summary>
    public int MaxControlledRuns { get; set; } = 18;

    /// <summary>
    /// How many runs of one user may run at once (R8.17), paused ones included. One more waits its turn; 5 by default.
    /// </summary>
    public int MaxRunningRunsPerUser { get; set; } = 5;

    /// <summary>How many runs of one workspace may run at once (R8.17); 15 by default.</summary>
    public int MaxRunningRunsPerWorkspace { get; set; } = 15;

    /// <summary>How many runs may run at once on the server (R8.17); 30 by default.</summary>
    public int MaxRunningRuns { get; set; } = 30;

    /// <summary>
    /// How many runs one user may have waiting or running at once (R8.10): a run no longer ends when its page closes,
    /// so without a cap a user could pile them up. A run over the cap is refused; 10 by default.
    /// </summary>
    public int MaxLiveRunsPerUser { get; set; } = 10;

    /// <summary>
    /// How many accepted runs the server keeps that haven't started (R8.17): each holds its workflow in memory while it
    /// waits. A run over the cap is refused; 100 by default.
    /// </summary>
    public int MaxWaitingRuns { get; set; } = 100;

    /// <summary>The most characters of an output shown in its run preview; 1000 by default.</summary>
    public int MaxPreviewLength { get; set; } = 1000;

    /// <summary>The most characters one widget output may have as text (the output-size quota, DEC-044); 1,000,000 by default.</summary>
    public int MaxOutputCharacters { get; set; } = 1_000_000;

    /// <summary>How many steps the step cache keeps across all workspaces (DEC-044); 500 by default.</summary>
    public int StepCacheSize { get; set; } = 500;

    /// <summary>How long a cached step stays usable, in minutes (DEC-044); 30 by default.</summary>
    public int StepCacheMinutes { get; set; } = 30;

    /// <summary>How long a step may take before the Step Inspector recommends a change (FCH6001), in seconds; 30 by default.</summary>
    public int SlowStepSeconds { get; set; } = 30;

    /// <summary>How many runs Executions keeps per workspace; the oldest go first (R1.41, DEC-032); 1000 by default.</summary>
    public int MaxRunsPerWorkspace { get; set; } = 1000;

    /// <summary>
    /// The most bytes one stored run's events may take; above it, previews and results are shortened (DEC-032);
    /// 2 MB by default.
    /// </summary>
    public int MaxRunBytes { get; set; } = 2 * 1024 * 1024;

    /// <summary>
    /// How many sensitive requests (sign-in, setup, credential tests, imports, exports, runs) one signed-in user, or one
    /// client address when nobody is signed in, may make per minute and policy; 20 by default.
    /// </summary>
    public int SensitiveRequestsPerMinute { get; set; } = 20;

    /// <summary>
    /// How many editing requests one user may make per minute and policy (R4.7, R4.12): Check, which the editor also
    /// sends a moment after each edit, the run-control commands of a paused run, and saves; 120 by default. The editor sends at
    /// most one live check a second, so typing never meets it.
    /// </summary>
    public int EditingRequestsPerMinute { get; set; } = 120;
}
