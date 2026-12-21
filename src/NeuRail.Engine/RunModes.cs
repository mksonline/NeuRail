using NeuRail.Core.Runs;

namespace NeuRail.Engine;

/// <summary>Where a run was started from: it decides whether the run may be a draft (DEC-089).</summary>
public enum RunSource
{
    /// <summary>The editor's Run, Render final and Preview plan, with someone watching.</summary>
    Editor,

    /// <summary>A schedule.</summary>
    Schedule,

    /// <summary>A trigger, such as a webhook or a new file.</summary>
    Trigger,

    /// <summary>A call to the workflow's API.</summary>
    Api,

    /// <summary>A template being used.</summary>
    Template,

    /// <summary>A project used as a widget inside another run.</summary>
    Nested,
}

/// <summary>
/// The rule of draft and final runs (DEC-089, spec §2 and §8): a run is final wherever nobody watches (schedule, trigger,
/// API) or the result is delivered (template, a nested project), whatever the request says; only the editor may ask for
/// a draft or a plan preview. Every entry point that starts a run takes its mode from here.
/// </summary>
public static class RunModes
{
    /// <summary>The mode and sample a run gets.</summary>
    /// <param name="source">Where the run was started from.</param>
    /// <param name="requested">The mode the request asked for.</param>
    /// <param name="sample">The sample the request asked for.</param>
    /// <returns>Final with no sample for every source but the editor and for any final request; otherwise what was asked, a draft getting <see cref="SampleOptions.Default"/> when it named none.</returns>
    public static (RunMode Mode, SampleOptions? Sample) For(RunSource source, RunMode requested, SampleOptions? sample) =>
        source != RunSource.Editor || requested == RunMode.Final
            ? (RunMode.Final, null)
            : (requested, sample ?? SampleOptions.Default);
}
