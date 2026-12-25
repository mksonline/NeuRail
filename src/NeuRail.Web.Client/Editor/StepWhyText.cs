using System.Globalization;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Runs;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// <i>Why did this run?</i> (DEC-091) in plain words, with the widget's own property and port names, for the terminal and
/// the Step Inspector. Names only: a step's why never holds values, so nothing here needs masking.
/// </summary>
public static class StepWhyText
{
    /// <summary>Why a step ran or was reused.</summary>
    /// <param name="why">What the run reported; <see langword="null"/> in runs stored before it was recorded.</param>
    /// <param name="fromCache">Whether the step's result came from the cache.</param>
    /// <param name="descriptor">The widget's descriptor, for its property and port names; <see langword="null"/> if unknown.</param>
    /// <returns>One sentence.</returns>
    public static string Describe(StepWhy? why, bool fromCache, WidgetDescriptor? descriptor) => why?.Kind switch
    {
        null => fromCache ? "Reused its last result." : "Ran.",
        StepWhyKind.CacheHit => "Reused its last result: nothing it depends on changed.",
        StepWhyKind.Changed when why.Changed.Count > 0 => $"Ran because {Join([.. why.Changed.Select(label => Part(label, descriptor))])} changed.",
        StepWhyKind.Changed or StepWhyKind.NoEarlierRun => "Ran: no earlier result of it is kept (its first run, or the cache was cleared or expired).",
        StepWhyKind.CacheOff => "Ran: the run was started with reuse off, so nothing was reused and what this step keeps was rebuilt.",
        StepWhyKind.RunThisStep => "Ran: Run this step always runs its widget and rebuilds what it keeps.",
        StepWhyKind.NotCacheable => "Ran: it acts outside the run, uses a key or a store, searches Knowledge, owns a frame or sets variables, so it always runs.",
        StepWhyKind.Breakpoint => "Ran: it has a breakpoint, so it runs to reach its checkpoints.",
        StepWhyKind.Pinned => "Didn't run: its outputs are pinned sample data.",
        _ => "Ran.",
    };

    /// <summary>A changed part of a step's key in words: a property or input by its label, or what a fixed part covers.</summary>
    /// <param name="label">The part's label, such as <c>property:prompt</c>.</param>
    /// <param name="descriptor">The widget's descriptor, or <see langword="null"/>.</param>
    /// <returns>The words, such as <c>Prompt</c> or <c>the input Documents</c>.</returns>
    public static string Part(string label, WidgetDescriptor? descriptor)
    {
        if (label.StartsWith("property:", StringComparison.Ordinal))
        {
            var id = label["property:".Length..];
            return descriptor?.Properties.FirstOrDefault(property => property.Id == id)?.Label ?? id;
        }

        if (label.StartsWith("input:", StringComparison.Ordinal))
        {
            var rest = label["input:".Length..];
            var port = rest.Split('/', '#')[0];
            return "the input " + (descriptor?.Inputs.FirstOrDefault(input => input.Id == port)?.Label ?? port);
        }

        return label switch
        {
            "settings" => "a saved assistant, credential or query value it uses",
            "widget" => "the widget's version",
            "input-settings" => "an input's settings",
            "linked-outputs" => "which of its outputs are linked",
            "store-label" => "the label of a store it reads",
            "source-tags" => "what is known of the sensitive columns of a file it reads",
            _ => label,
        };
    }

    /// <summary>A token count for the terminal and the inspector, such as <c>412 tokens (380 in, 32 out)</c>.</summary>
    /// <param name="usage">The step's usage, or <see langword="null"/>.</param>
    /// <returns>The text, or <see langword="null"/> when no tokens were reported.</returns>
    public static string? Tokens(ModelUsage? usage) => usage?.TotalTokens is not { } total
        ? null
        : string.Create(CultureInfo.InvariantCulture, $"{total:N0} tokens ({usage.InputTokens ?? 0:N0} in, {usage.OutputTokens ?? 0:N0} out)");

    private static string Join(IReadOnlyList<string> items) => items.Count switch
    {
        1 => items[0],
        2 => $"{items[0]} and {items[1]}",
        _ => string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1],
    };
}
