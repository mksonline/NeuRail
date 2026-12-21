using NeuRail.Core.Artifacts;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Media.Shared;

/// <summary>
/// What one Presentation or Doodle Video run found and decided: issues for the Issues tab and the manifest, and
/// inferences (column matches, joins, chart choices, beat matches) with the user's corrections applied (spec "Infer,
/// then flag", DEC-093).
/// </summary>
internal sealed class DeckFindings(IReadOnlyList<Override> corrections)
{
    /// <summary>The most issues of one code kept per run.</summary>
    public const int MaxPerCode = 50;

    private readonly Dictionary<string, int> _perCode = new(StringComparer.Ordinal);
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);

    /// <summary>Issues in the order found, each with the slide it is about (0 for none).</summary>
    public List<(int Slide, ValidationIssue Issue)> Issues { get; } = [];

    /// <summary>Inferences by subject.</summary>
    public Dictionary<string, List<Inference>> Inferences { get; } = new(StringComparer.Ordinal);

    /// <summary>Corrections applied this run.</summary>
    public List<InferenceResolution> Applied { get; } = [];

    /// <summary>Corrections whose input changed (FCH6006).</summary>
    public List<Override> Stale { get; } = [];

    /// <summary>Whether an error was found.</summary>
    public bool HasErrors => Issues.Any(found => found.Issue.Severity == IssueSeverity.Error);

    public void Error(int slide, string code, string message, string recommendation) => Add(slide, ValidationIssue.Error(code, message, recommendation));

    public void Warning(int slide, string code, string message, string recommendation) => Add(slide, ValidationIssue.Warning(code, message, recommendation));

    public void Info(int slide, string code, string message, string recommendation) => Add(slide, ValidationIssue.Info(code, message, recommendation));

    /// <summary>Adds an issue once (the same code and message twice is kept once), at most <see cref="MaxPerCode"/> per code.</summary>
    public void Add(int slide, ValidationIssue issue)
    {
        if (!_seen.Add(issue.Code + "\n" + issue.Message))
        {
            return;
        }

        var count = _perCode.GetValueOrDefault(issue.Code);
        if (count < MaxPerCode)
        {
            _perCode[issue.Code] = count + 1;
            Issues.Add((slide, issue));
        }
    }

    /// <summary>Keeps an inference with the user's correction applied; returns how it resolved.</summary>
    public InferenceResolution Decide(Inference inference)
    {
        var resolution = Overrides.Resolve(Core.Artifacts.Inferences.Limit(inference), corrections);
        if (!Inferences.TryGetValue(inference.Subject, out var list))
        {
            Inferences[inference.Subject] = list = [];
        }

        list.Add(resolution.Inference);
        if (resolution.Unapplied is { } stale)
        {
            Stale.Add(stale);
        }

        if (resolution.Applied is not null)
        {
            Applied.Add(resolution);
        }

        return resolution;
    }

    /// <summary>
    /// Reports what was found: corrections applied to the terminal, stale ones as FCH6006, every issue to the Issues tab;
    /// the first error stops the run.
    /// </summary>
    /// <param name="context">The widget's context.</param>
    /// <exception cref="WidgetException">An error was found.</exception>
    public void Report(IWidgetContext context)
    {
        if (Overrides.Trace(Applied) is { } trace)
        {
            context.RaiseTrace(trace);
        }

        var stale = Stale.Concat(Overrides.Unmatched(corrections, Inferences.Values.SelectMany(list => list))).Distinct().ToList();
        if (stale.Count > 0)
        {
            Warning(0, IssueCodes.StaleCorrection, $"{stale.Count} correction{(stale.Count == 1 ? string.Empty : "s")} of yours no longer appl{(stale.Count == 1 ? "ies" : "y")}, because the storyboard or the data behind it changed ({string.Join(", ", stale.Take(5).Select(correction => correction.Subject))}).", "Open the Decisions tab to re-attach or drop it. It isn't applied until you do.");
        }

        foreach (var (_, issue) in Issues)
        {
            context.ReportIssue(issue);
        }

        if (Issues.FirstOrDefault(found => found.Issue.Severity == IssueSeverity.Error) is { Issue: { } error })
        {
            var more = Issues.Count(found => found.Issue.Severity == IssueSeverity.Error) - 1;
            throw new WidgetException(error.Message + (more > 0 ? $" ({more} more in the Issues tab.)" : string.Empty), error.Recommendation);
        }
    }
}
