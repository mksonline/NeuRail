namespace NeuRail.Core.Runs;

/// <summary>
/// The model tokens a step used (DEC-091), summed over its calls to chat and embedding models. A count is
/// <see langword="null"/> when no call reported it; providers differ in what they report.
/// </summary>
/// <param name="InputTokens">Tokens sent: prompts, documents and texts to embed.</param>
/// <param name="OutputTokens">Tokens received in replies.</param>
public sealed record ModelUsage(long? InputTokens, long? OutputTokens)
{
    /// <summary>Input and output together, or <see langword="null"/> when neither was reported.</summary>
    public long? TotalTokens => InputTokens is null && OutputTokens is null ? null : (InputTokens ?? 0) + (OutputTokens ?? 0);
}
