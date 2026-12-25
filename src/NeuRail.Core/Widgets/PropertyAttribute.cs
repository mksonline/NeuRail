namespace NeuRail.Core.Widgets;

/// <summary>
/// Declares a public get/set property as a user-configurable widget property. Its initial value is the default; the
/// editor is inferred from its type unless <see cref="Editor"/> is set. Never use a property for a secret: reference a
/// credential with <see cref="CredentialRef"/> instead.
/// </summary>
/// <param name="label">The label shown on the node card.</param>
[AttributeUsage(AttributeTargets.Property)]
public sealed class PropertyAttribute(string label) : Attribute
{
    /// <summary>The label shown on the node card.</summary>
    public string Label { get; } = label;

    /// <summary>Whether the property must have a value before the widget runs.</summary>
    public bool Required { get; set; }

    /// <summary>An optional tooltip.</summary>
    public string? Description { get; set; }

    /// <summary>An optional hint shown in an empty field, for example <c>e.g. llama3.2</c>.</summary>
    public string? Placeholder { get; set; }

    /// <summary>Where the property appears; <see cref="PropertyGroup.Advanced"/> goes under "Additional parameters".</summary>
    public PropertyGroup Group { get; set; } = PropertyGroup.Basic;

    /// <summary>The smallest allowed number, or <see cref="double.NaN"/> for no limit (attribute values can't be null).</summary>
    public double Min { get; set; } = double.NaN;

    /// <summary>The largest allowed number, or <see cref="double.NaN"/> for no limit.</summary>
    public double Max { get; set; } = double.NaN;

    /// <summary>The most characters a text may have, or 0 for no limit (R7.15, DEC-148).</summary>
    public int MaxLength { get; set; }

    /// <summary>
    /// The file types a path may end in, each with its dot and in lower case, such as <c>.docx</c> (R7.15, DEC-148);
    /// <see langword="null"/> for any.
    /// </summary>
    public string[]? Extensions { get; set; }

    /// <summary>An editor key from <see cref="Editors"/> (or a registered custom one) that replaces the inferred editor.</summary>
    public string? Editor { get; set; }

    /// <summary>
    /// Marks a text property whose value the widget sends to a server, such as a header or a request body. Only such
    /// properties may hold <c>$api:</c> references to API keys (R1.39); the editor offers keys only there (R1.50).
    /// </summary>
    public bool SendsToServer { get; set; }

    /// <summary>
    /// For a <see cref="SendsToServer"/> property: the C# name of the widget's string property that holds the URL the
    /// value goes to (R1.51, DEC-047). The engine fills an <c>$api:</c> key in only when that URL's host is one the key
    /// is bound to; without a target host, a key bound to hosts is refused here.
    /// </summary>
    public string? TargetHostProperty { get; set; }
}
