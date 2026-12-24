using System.Globalization;
using System.Text.Json.Nodes;
using NeuRail.Core.Validation;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// One-click fixes and their Undo (R7.16, DEC-148). A fix sets or clears one property of one widget, on the user's click,
/// as one step. Undo takes back the last fix whose property still has the value the fix gave it, so it never overwrites
/// something typed since. Other edits aren't in this list.
/// </summary>
public sealed partial class EditorModel
{
    /// <summary>The most fixes that can be taken back.</summary>
    public const int MaxUndo = 50;

    private readonly List<FixStep> _fixes = [];

    private sealed record FixStep(IssueFix Fix, JsonNode? Before, JsonNode? After);

    /// <summary>Whether a fix would change the workflow: its widget has the property, and the property isn't already as the fix leaves it.</summary>
    /// <param name="fix">The fix.</param>
    /// <returns><see langword="true"/> when a click would do something.</returns>
    public bool CanApply(IssueFix fix)
    {
        ArgumentNullException.ThrowIfNull(fix);
        return Find(fix.WidgetId) is { } node
            && node.Descriptor?.Properties.FirstOrDefault(property => property.Id == fix.Property) is { } property
            && (fix.Value is { } number
                ? property.ValueType is "integer" or "number" && double.IsFinite(number)
                    && !(JsonNumbers.TryGetDouble(node.ValueOf(property), out var current) && current.Equals(number))
                : node.IsSet(fix.Property));
    }

    /// <summary>Applies a fix the user clicked, as one Undo step.</summary>
    /// <param name="fix">The fix.</param>
    /// <returns><see langword="true"/> when it changed the workflow.</returns>
    public bool Apply(IssueFix fix)
    {
        if (!CanApply(fix))
        {
            return false;
        }

        var before = Find(fix.WidgetId)!.Properties[fix.Property]?.DeepClone();

        // Parsed, so the number reads as an integer or a double, whichever the property takes.
        var after = fix.Value is { } number ? JsonNode.Parse(number.ToString("R", CultureInfo.InvariantCulture)) : null;
        _fixes.Add(new FixStep(fix, before, after));
        if (_fixes.Count > MaxUndo)
        {
            _fixes.RemoveAt(0);
        }

        SetProperty(fix.WidgetId, fix.Property, after?.DeepClone());
        return true;
    }

    /// <summary>Whether there is a fix to take back.</summary>
    public bool CanUndo => LastFix() is not null;

    /// <summary>What Undo does, for its button.</summary>
    public string UndoLabel => LastFix() is { } step ? $"Undo: {step.Fix.Label}" : "Undo a fix";

    /// <summary>Takes back the last fix.</summary>
    /// <returns><see langword="true"/> when it changed the workflow.</returns>
    public bool Undo()
    {
        if (LastFix() is not { } step)
        {
            return false;
        }

        _fixes.RemoveRange(_fixes.IndexOf(step), _fixes.Count - _fixes.IndexOf(step));
        SetProperty(step.Fix.WidgetId, step.Fix.Property, step.Before?.DeepClone());
        return true;
    }

    private FixStep? LastFix() => _fixes.FindLast(step => Find(step.Fix.WidgetId) is { } node && JsonNode.DeepEquals(node.Properties[step.Fix.Property], step.After));
}
