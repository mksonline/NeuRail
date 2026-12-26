using NeuRail.Core.Services;

namespace NeuRail.Widgets.Shared.ModelCalls;

/// <summary>
/// Something a model may call (R7.3, DEC-139): a tool of the Tools page (<see cref="CallableTool"/>) or a helper in a
/// lead's frame (<see cref="CallableHelper"/>). The model sees the name, the description and the inputs; every value is text.
/// </summary>
internal interface IModelCallable
{
    /// <summary>The name the model calls it by: ASCII letters, digits and <c>_</c>, at most 64, which every provider takes.</summary>
    string Name { get; }

    /// <summary>What it is for, in the words the model reads.</summary>
    string Description { get; }

    /// <summary>What it takes. All of them are required, but those <see cref="Optional"/> names.</summary>
    IReadOnlyList<ToolInput> Inputs { get; }

    /// <summary>
    /// The inputs a call may leave out; none unless it says so. A tool of the project has none: its inputs are checked
    /// by its own description. What NeuRail itself offers, such as a Hub's totals, can have them.
    /// </summary>
    IReadOnlySet<string> Optional => System.Collections.Frozen.FrozenSet<string>.Empty;

    /// <summary>Whether it changes nothing outside the run. When not, <see cref="CallLoop"/> asks the user first.</summary>
    bool OnlyReads { get; }

    /// <summary>Whether it may send something over the network, which the question to the user says.</summary>
    bool MayUseNetwork { get; }

    /// <summary>Does it. Only <see cref="ModelCall.RunAsync"/> calls this, with values that were checked.</summary>
    /// <param name="inputs">One value per declared input, by its declared name; one that is <see cref="Optional"/> may be missing.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The result, or what went wrong, for the model.</returns>
    Task<ModelCallResult> CallAsync(IReadOnlyDictionary<string, string> inputs, CancellationToken cancellationToken);
}

/// <summary>What a call came to; the model reads it.</summary>
/// <param name="Text">The result, or what went wrong.</param>
/// <param name="Failed">Whether it went wrong, or was refused.</param>
internal sealed record ModelCallResult(string Text, bool Failed = false)
{
    /// <summary>A call that went wrong or was refused.</summary>
    /// <param name="message">What happened.</param>
    /// <param name="recommendation">What to do about it.</param>
    /// <returns>The result.</returns>
    public static ModelCallResult Error(string message, string? recommendation = null) =>
        new(string.IsNullOrWhiteSpace(recommendation) ? message : $"{message} {recommendation}", Failed: true);
}
