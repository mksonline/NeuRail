using System.Globalization;

namespace NeuRail.Core.Ontology;

/// <summary>What an <see cref="OntologyValue"/> is.</summary>
public enum OntologyValueKind
{
    /// <summary>Text.</summary>
    Text,

    /// <summary>A number, kept as written (JSON's number grammar), so nothing is rounded.</summary>
    Number,

    /// <summary><c>true</c> or <c>false</c>.</summary>
    Boolean,

    /// <summary>No value (<c>null</c>).</summary>
    Null,

    /// <summary>A list of values.</summary>
    List,

    /// <summary>A map from names to values.</summary>
    Map,
}

/// <summary>
/// A value under a key NeuRail doesn't use (kept and written back unchanged, R2.19) or a structured annotation, such as
/// <c>neurail.sensitivity_override</c>. A YAML plain scalar is typed by the JSON rules: <c>null</c> or <c>~</c> is
/// <see cref="OntologyValueKind.Null"/>, <c>true</c> and <c>false</c> are booleans, a JSON number is a number, and
/// anything else (<c>yes</c>, <c>0x1F</c>, <c>1_000</c>) is text, so YAML and JSON agree on every value.
/// </summary>
public sealed class OntologyValue : IEquatable<OntologyValue>
{
    private OntologyValue(OntologyValueKind kind, string? text, IReadOnlyList<OntologyValue>? items, OntologyMap<OntologyValue>? entries)
    {
        Kind = kind;
        Text = text;
        Items = items ?? [];
        Entries = entries ?? OntologyMap<OntologyValue>.Empty;
    }

    /// <summary>The <c>null</c> value.</summary>
    public static OntologyValue Null { get; } = new(OntologyValueKind.Null, null, null, null);

    /// <summary>What the value is.</summary>
    public OntologyValueKind Kind { get; }

    /// <summary>
    /// The text of a <see cref="OntologyValueKind.Text"/>, the digits of a <see cref="OntologyValueKind.Number"/>, or
    /// <c>true</c>/<c>false</c>; <see langword="null"/> otherwise.
    /// </summary>
    public string? Text { get; }

    /// <summary>The items of a <see cref="OntologyValueKind.List"/>; empty otherwise.</summary>
    public IReadOnlyList<OntologyValue> Items { get; }

    /// <summary>The entries of a <see cref="OntologyValueKind.Map"/>; empty otherwise.</summary>
    public OntologyMap<OntologyValue> Entries { get; }

    /// <summary>Whether the value is text, a number or a boolean.</summary>
    public bool IsScalar => Kind is OntologyValueKind.Text or OntologyValueKind.Number or OntologyValueKind.Boolean;

    /// <summary>A text value.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The value.</returns>
    public static OntologyValue Of(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new(OntologyValueKind.Text, text, null, null);
    }

    /// <summary>A boolean value.</summary>
    /// <param name="value">The boolean.</param>
    /// <returns>The value.</returns>
    public static OntologyValue Of(bool value) => new(OntologyValueKind.Boolean, value ? "true" : "false", null, null);

    /// <summary>A number value.</summary>
    /// <param name="number">The number as written, in JSON's number grammar, such as <c>0.97</c> or <c>-3e2</c>.</param>
    /// <returns>The value.</returns>
    /// <exception cref="ArgumentException">The text isn't a JSON number.</exception>
    public static OntologyValue Number(string number)
    {
        ArgumentNullException.ThrowIfNull(number);
        return IsJsonNumber(number)
            ? new(OntologyValueKind.Number, number, null, null)
            : throw new ArgumentException($"\"{number}\" isn't a JSON number.", nameof(number));
    }

    /// <summary>A number value.</summary>
    /// <param name="number">The number.</param>
    /// <returns>The value.</returns>
    public static OntologyValue Number(decimal number) => new(OntologyValueKind.Number, number.ToString(CultureInfo.InvariantCulture), null, null);

    /// <summary>A list value.</summary>
    /// <param name="items">The items.</param>
    /// <returns>The value.</returns>
    public static OntologyValue List(IEnumerable<OntologyValue> items) => new(OntologyValueKind.List, null, [.. items], null);

    /// <summary>A map value.</summary>
    /// <param name="entries">The entries.</param>
    /// <returns>The value.</returns>
    public static OntologyValue Map(OntologyMap<OntologyValue> entries) => new(OntologyValueKind.Map, null, null, entries ?? throw new ArgumentNullException(nameof(entries)));

    /// <summary>Whether text follows JSON's number grammar: <c>-?(0|[1-9]\d*)(\.\d+)?([eE][+-]?\d+)?</c>.</summary>
    /// <param name="text">The text.</param>
    /// <returns><see langword="true"/> for a JSON number.</returns>
    public static bool IsJsonNumber(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var at = 0;
        if (at < text.Length && text[at] == '-')
        {
            at++;
        }

        if (at >= text.Length || !char.IsAsciiDigit(text[at]))
        {
            return false;
        }

        if (text[at] == '0')
        {
            at++;
        }
        else
        {
            while (at < text.Length && char.IsAsciiDigit(text[at]))
            {
                at++;
            }
        }

        if (at < text.Length && text[at] == '.')
        {
            at++;
            if (!Digits(text, ref at))
            {
                return false;
            }
        }

        if (at < text.Length && text[at] is 'e' or 'E')
        {
            at++;
            if (at < text.Length && text[at] is '+' or '-')
            {
                at++;
            }

            if (!Digits(text, ref at))
            {
                return false;
            }
        }

        return at == text.Length;
    }

    private static bool Digits(string text, ref int at)
    {
        var start = at;
        while (at < text.Length && char.IsAsciiDigit(text[at]))
        {
            at++;
        }

        return at > start;
    }

    /// <inheritdoc />
    public bool Equals(OntologyValue? other) =>
        other is not null && other.Kind == Kind && other.Text == Text && other.Items.SequenceEqual(Items) && other.Entries.Equals(Entries);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as OntologyValue);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Kind, Text, Items.Count, Entries.Count);

    /// <inheritdoc />
    public override string ToString() => Kind switch
    {
        OntologyValueKind.Null => "null",
        OntologyValueKind.List => $"[{Items.Count} items]",
        OntologyValueKind.Map => $"{{{Entries.Count} entries}}",
        _ => Text!,
    };
}
