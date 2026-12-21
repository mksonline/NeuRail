namespace NeuRail.Core.Runs;

/// <summary>One part a sampled draft may render, such as a scene, a chapter or a slide (DEC-089, spec §3).</summary>
/// <param name="Number">Its 1-based position.</param>
/// <param name="Kind">Its kind, such as <c>title</c>, <c>chart</c> or <c>bullets</c>; Smart picks one of each.</param>
public sealed record SampleCandidate(int Number, string Kind)
{
    /// <summary>Whether it has a warning or a low-confidence decision; Smart picks it.</summary>
    public bool Flagged { get; init; }

    /// <summary>Whether its inputs changed since the last draft; Smart and Changed only pick it.</summary>
    public bool Changed { get; init; }
}

/// <summary>Picks the parts a sampled draft renders (DEC-089, spec §3), the same way for every media widget.</summary>
public static class Sampling
{
    /// <summary>The parts to render, in their order.</summary>
    /// <param name="candidates">Every part, in order.</param>
    /// <param name="sample">The sample; <see langword="null"/> or a share of 100 renders everything.</param>
    /// <returns>The numbers of the parts to render, ascending.</returns>
    public static IReadOnlyList<int> Pick(IReadOnlyList<SampleCandidate> candidates, SampleOptions? sample)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        var all = candidates.Select(candidate => candidate.Number).ToList();
        if (sample is null || candidates.Count == 0)
        {
            return all;
        }

        if (sample.Strategy == SampleStrategy.Selected)
        {
            return [.. all.Where(sample.Selection.Contains)];
        }

        if (sample.Strategy == SampleStrategy.ChangedOnly)
        {
            return [.. candidates.Where(candidate => candidate.Changed).Select(candidate => candidate.Number)];
        }

        if (sample.Share >= 100)
        {
            return all;
        }

        // At least one part, never more than the share allows (rounded up, so 20 % of 4 is 1 and of 6 is 2).
        var count = Math.Max(1, (int)Math.Ceiling(candidates.Count * (double)sample.Share / 100.0));
        var picked = sample.Strategy switch
        {
            SampleStrategy.Start => all.Take(count),
            SampleStrategy.Spread => Spread(all, count),
            _ => Smart(candidates, count),
        };
        return [.. picked.Order()];
    }

    private static IEnumerable<int> Spread(List<int> all, int count)
    {
        var step = all.Count / (double)count;
        return Enumerable.Range(0, count).Select(i => all[(int)Math.Floor(i * step)]).Distinct();
    }

    // The intro first, then flagged and changed parts, then one of each kind not yet picked, up to the count.
    private static IEnumerable<int> Smart(IReadOnlyList<SampleCandidate> candidates, int count)
    {
        var picked = new List<int>(count);
        void Add(SampleCandidate candidate)
        {
            if (picked.Count < count && !picked.Contains(candidate.Number))
            {
                picked.Add(candidate.Number);
            }
        }

        Add(candidates[0]);
        foreach (var candidate in candidates.Where(candidate => candidate.Flagged || candidate.Changed))
        {
            Add(candidate);
        }

        var kinds = new HashSet<string>(candidates.Where(candidate => picked.Contains(candidate.Number)).Select(candidate => candidate.Kind), StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in candidates.Where(candidate => kinds.Add(candidate.Kind)))
        {
            Add(candidate);
        }

        return picked;
    }
}

/// <summary>
/// A setting with a draft and a final value (DEC-089, spec §4), such as a resolution or a number of rounds; a plan
/// preview takes the draft value.
/// </summary>
/// <typeparam name="T">The setting's type.</typeparam>
/// <param name="Draft">The value in drafts and plan previews.</param>
/// <param name="Final">The value in final runs.</param>
public sealed record QualityProfile<T>(T Draft, T Final)
{
    /// <summary>The value for a run mode.</summary>
    /// <param name="mode">The run's mode.</param>
    /// <returns><see cref="Final"/> in a final run, otherwise <see cref="Draft"/>.</returns>
    public T For(RunMode mode) => mode == RunMode.Final ? Final : Draft;
}
