namespace NeuRail.Infrastructure.Audit;

/// <summary>What can start a run (R4.9), as stored on a run and in its audit events.</summary>
public static class RunTriggers
{
    /// <summary>A user ran the workflow in the editor: Run, Run this step, Run to here or a Chat message.</summary>
    public const string Editor = "editor";
}
