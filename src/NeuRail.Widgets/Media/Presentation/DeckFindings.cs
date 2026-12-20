using NeuRail.Core.Artifacts;
using NeuRail.Core.Validation;

namespace NeuRail.Widgets.Media.Presentation;

/// <summary>
/// What one Presentation run found and decided: issues for the Issues tab and the manifest, and inferences (column
/// matches, joins, chart choices) with the user's corrections applied (spec "Infer, then flag", DEC-093).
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
}
