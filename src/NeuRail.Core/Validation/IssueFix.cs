using System.Text.Json.Serialization;

namespace NeuRail.Core.Validation;

/// <summary>
/// What one click can do about an issue (R7.16, DEC-148): clear one property of one widget, or set it to a number. It
/// can't hold a text, so it never holds a secret. The editor offers it and never applies it by itself.
/// </summary>
/// <param name="Label">What the button says, such as <c>Clear the connection</c>.</param>
/// <param name="WidgetId">The widget, by id; empty until the issue is placed on one (<see cref="ValidationIssue.On"/>).</param>
/// <param name="Property">The property, by id.</param>
/// <param name="Value">The number to set; <see langword="null"/> clears the property.</param>
public sealed record IssueFix(string Label, string WidgetId, string Property, double? Value = null)
{
    /// <summary>Whether the fix clears the property.</summary>
    [JsonIgnore]
    public bool Clears => Value is null;
}
