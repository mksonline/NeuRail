namespace Flowchemy.Core.Widgets;

/// <summary>
/// Declares an external component a widget needs on the server, such as an OCR program or an interpreter (R1.54,
/// DEC-051). A detector checks the machine; a missing component shows as a readiness warning and never blocks designing.
/// At run time a missing required component stops only the branch that needs it (FCH5008); an optional one only lowers
/// what the widget can do, and the widget explains that itself.
/// </summary>
/// <param name="component">The component's id, for example <c>ocr</c>, <c>python</c> or <c>libreoffice</c>.</param>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class RequiresAttribute(string component) : Attribute
{
    /// <summary>The component's id: lower-case letters, digits and hyphens.</summary>
    public string Component { get; } = component;

    /// <summary>The lowest version that works, such as <c>3.10</c>; <see langword="null"/> for any.</summary>
    public string? MinVersion { get; set; }

    /// <summary>What the widget uses the component for, in a short sentence.</summary>
    public string? Purpose { get; set; }

    /// <summary>What the user can do without it.</summary>
    public string? Alternative { get; set; }

    /// <summary>Whether the widget still runs without the component (with less ability).</summary>
    public bool Optional { get; set; }
}
