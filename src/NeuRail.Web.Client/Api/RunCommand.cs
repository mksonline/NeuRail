namespace NeuRail.Web.Client.Api;

/// <summary>What the editor tells a run that waits at a breakpoint (DEC-081).</summary>
public enum RunCommand
{
    /// <summary>Run the widget and pause before the next one.</summary>
    Step,

    /// <summary>Pause at the widget's next checkpoint, or before the next widget.</summary>
    StepInto,

    /// <summary>Run on to the next breakpoint.</summary>
    Continue,

    /// <summary>Stop the run.</summary>
    Stop,

    /// <summary>Ask a run that runs to wait at the next place it can (R8.16).</summary>
    Pause,
}
