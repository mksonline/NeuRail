namespace NeuRail.Web.Client.Api;

/// <summary>
/// A cost estimate in model calls and tokens; no prices, since they change and local models cost nothing (owner,
/// 2026-12-13). A token is taken as about four characters.
/// </summary>
/// <param name="ModelCalls">How many steps call a model.</param>
/// <param name="ExternalCalls">How many of them go to a provider that isn't local.</param>
/// <param name="InputTokens">About how many tokens the model steps read, or <see langword="null"/> before the first run.</param>
/// <param name="OutputTokens">About how many tokens they write: from the last run, else from their output limits; <see langword="null"/> when unknown.</param>
/// <param name="FromRunAt">The stored run the tokens come from, or <see langword="null"/> when they come from the design.</param>
public sealed record CostEstimateDto(int ModelCalls, int ExternalCalls, int? InputTokens, int? OutputTokens, DateTime? FromRunAt)
{
    /// <summary>
    /// The same estimate for a draft run (R3.20): repeat frames run one round, so their members count once instead of
    /// their maximum rounds; <see langword="null"/> when a draft costs the same as a final run.
    /// </summary>
    public CostEstimateDto? Draft { get; init; }
}
