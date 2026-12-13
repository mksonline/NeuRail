using Flowchemy.Core.Runs;

namespace Flowchemy.Web.Client.Api;

/// <summary>A stored run with its events, for the Step Inspector (R1.41, R1.58).</summary>
/// <param name="Run">The run.</param>
/// <param name="Labels">Each widget's label when the run started, by widget id.</param>
/// <param name="Events">The run's events in order, as the browser saw them.</param>
public sealed record RunDetailDto(RunSummaryDto Run, IReadOnlyDictionary<string, string> Labels, IReadOnlyList<RunEvent> Events);
