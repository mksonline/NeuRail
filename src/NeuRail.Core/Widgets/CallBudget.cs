using System.Globalization;

namespace NeuRail.Core.Widgets;

/// <summary>
/// What the models that work on one task may use together, and what they have used (R7.5, R7.10, DEC-140, DEC-145). A
/// budget can count in another one: a helper has its own limits and takes from what its lead has left, and whichever ends
/// first stops it. What was used only ever grows. One model at a time counts here, as widgets run one after another.
/// </summary>
public sealed class CallBudget
{
    private readonly CallBudget? _shared;
    private readonly HashSet<string> _refused = new(StringComparer.Ordinal);
    private int _calls;

    /// <summary>Creates a budget.</summary>
    /// <param name="maxSteps">The most calls the models may ask for.</param>
    /// <param name="maxTokens">The most tokens, read and written, in all of their requests together.</param>
    /// <param name="shared">The budget everything is also counted in, or <see langword="null"/>.</param>
    public CallBudget(int maxSteps, long maxTokens, CallBudget? shared = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxSteps, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxTokens, 1);
        (MaxSteps, MaxTokens, _shared) = (maxSteps, maxTokens, shared);
    }

    /// <summary>The most calls this budget allows by itself.</summary>
    public int MaxSteps { get; }

    /// <summary>The most tokens this budget allows by itself.</summary>
    public long MaxTokens { get; }

    /// <summary>The calls asked for so far.</summary>
    public int Steps { get; private set; }

    /// <summary>The tokens used so far.</summary>
    public long Tokens { get; private set; }

    /// <summary>Whether some of <see cref="Tokens"/> is an estimate, because a server didn't count.</summary>
    public bool Estimated { get; private set; }

    /// <summary>The calls that are left, here and in the shared budget.</summary>
    public int StepsLeft => Math.Max(0, Math.Min(MaxSteps - Steps, _shared?.StepsLeft ?? int.MaxValue));

    /// <summary>The tokens that are left, here and in the shared budget.</summary>
    public long TokensLeft => Math.Max(0, Math.Min(MaxTokens - Tokens, _shared?.TokensLeft ?? long.MaxValue));

    /// <summary>The budget that has the fewest steps left: this one, or the one it shares.</summary>
    public CallBudget TightestInSteps => _shared is not null && _shared.StepsLeft < MaxSteps - Steps ? _shared.TightestInSteps : this;

    /// <summary>The budget that has the fewest tokens left: this one, or the one it shares.</summary>
    public CallBudget TightestInTokens => _shared is not null && _shared.TokensLeft < MaxTokens - Tokens ? _shared.TightestInTokens : this;

    /// <summary>Counts a call a model asked for, whether it runs or not.</summary>
    public void UseStep()
    {
        Steps++;
        _shared?.UseStep();
    }

    /// <summary>Counts tokens a model used.</summary>
    /// <param name="tokens">How many, read and written.</param>
    /// <param name="estimated">Whether the server didn't count them.</param>
    public void UseTokens(long tokens, bool estimated = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tokens);
        Tokens += tokens;
        Estimated |= estimated;
        _shared?.UseTokens(tokens, estimated);
    }

    /// <summary>Remembers a call the user refused, for everybody who counts in the same budget.</summary>
    /// <param name="call">The call with its inputs, as one text.</param>
    public void Refuse(string call)
    {
        ArgumentNullException.ThrowIfNull(call);
        if (_shared is null)
        {
            _refused.Add(call);
        }
        else
        {
            _shared.Refuse(call);
        }
    }

    /// <summary>Whether the user refused exactly this call, whoever asked for it.</summary>
    /// <param name="call">The call with its inputs, as one text.</param>
    /// <returns><see langword="true"/> when it was refused.</returns>
    public bool WasRefused(string call) => _shared?.WasRefused(call) ?? _refused.Contains(call);

    /// <summary>An id for the next call the terminal shows, different for every call of the task.</summary>
    /// <returns>The id.</returns>
    public string NextId() => _shared?.NextId() ?? (++_calls).ToString(CultureInfo.InvariantCulture);
}
