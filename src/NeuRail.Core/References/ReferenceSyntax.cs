namespace NeuRail.Core.References;

/// <summary>
/// A reserved sign that refers to a workspace resource by name in text: <see cref="Variable"/> (<c>$var:</c>, owner
/// decision Q18), <see cref="ApiKey"/> (<c>$api:</c>, Q19), <see cref="Store"/> (<c>$store:</c>, Q20) and
/// <see cref="Ontology"/> (<c>$onto:</c>, DEC-069), as in
/// <c>Hello $var:Audience!</c>. The name runs to the
/// first character that can't be part of a name (<see cref="ReferenceNames"/>). A sign is reserved, whatever its case:
/// it always starts a reference, there is no escape, and a sign without a valid name after it is an
/// <see cref="ReferenceTokenKind.Invalid"/> reference, never plain text.
/// </summary>
/// <remarks>
/// One parser for the browser (the resource pages), the server (where a resource is used) and, from M7, the engine that
/// fills references in, so the syntax can't drift (DEC-041, DEC-042, DEC-043). The set of signs is closed: each is reserved in
/// every text, so a new one is a Core change.
/// </remarks>
public sealed class ReferenceSyntax
{
    private ReferenceSyntax(string prefix, string resource)
    {
        Prefix = prefix;
        Resource = resource;
    }

    /// <summary>Variable references, <c>$var:Name</c> (R1.38, Q18).</summary>
    public static ReferenceSyntax Variable { get; } = new("$var:", "variable");

    /// <summary>API key references, <c>$api:Name</c> (R1.39, Q19), allowed only where a widget sends the value to a server.</summary>
    public static ReferenceSyntax ApiKey { get; } = new("$api:", "API key");

    /// <summary>
    /// Document store references, <c>$store:Name</c> (R1.40, Q20), written in a widget's store field; the path of a file
    /// inside the store goes in a field of its own.
    /// </summary>
    public static ReferenceSyntax Store { get; } = new("$store:", "document store");

    /// <summary>
    /// Ontology references, <c>$onto:Name</c> (R2.20, DEC-069), written in a widget's ontology field: the workspace
    /// ontology that describes the widget's source (<see cref="Ontology.OntologyReference"/>).
    /// </summary>
    public static ReferenceSyntax Ontology { get; } = new("$onto:", "ontology");

    /// <summary>Every reserved sign.</summary>
    public static IReadOnlyList<ReferenceSyntax> All { get; } = [Variable, ApiKey, Store, Ontology];

    /// <summary>The sign that starts a reference, such as <c>$var:</c>.</summary>
    public string Prefix { get; }

    /// <summary>What a reference points to, in words for messages, such as "variable".</summary>
    public string Resource { get; }

    /// <summary>The first reserved sign a text contains, in the order of <see cref="All"/>.</summary>
    /// <param name="text">The text, such as a value that may not contain references.</param>
    /// <returns>The syntax whose sign the text contains in any case, or <see langword="null"/> when it has none.</returns>
    public static ReferenceSyntax? FindAny(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return All.FirstOrDefault(syntax => syntax.HasReferences(text));
    }

    /// <summary>The reference to a name, such as <c>$var:Audience</c>.</summary>
    /// <param name="name">The resource's name.</param>
    /// <returns>The sign followed by the name.</returns>
    public string Reference(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Prefix + name;
    }

    /// <summary>Splits text into plain text, references and invalid references of this sign, in order.</summary>
    /// <param name="text">The text, such as a widget's property value.</param>
    /// <returns>The parts, which together cover the whole text; none when the text is empty.</returns>
    public IReadOnlyList<ReferenceToken> Tokenize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var tokens = new List<ReferenceToken>();
        var textStart = 0;
        var at = text.IndexOf(Prefix, StringComparison.OrdinalIgnoreCase);
        while (at >= 0)
        {
            if (at > textStart)
            {
                tokens.Add(new ReferenceToken(ReferenceTokenKind.Text, textStart, at - textStart, null));
            }

            var nameStart = at + Prefix.Length;
            var nameEnd = nameStart;
            while (nameEnd < text.Length && ReferenceNames.IsPart(text[nameEnd]))
            {
                nameEnd++;
            }

            var name = text[nameStart..nameEnd];
            tokens.Add(ReferenceNames.IsValid(name)
                ? new ReferenceToken(ReferenceTokenKind.Reference, at, nameEnd - at, name)
                : new ReferenceToken(ReferenceTokenKind.Invalid, at, nameEnd - at, null));
            textStart = nameEnd;
            at = text.IndexOf(Prefix, textStart, StringComparison.OrdinalIgnoreCase);
        }

        if (textStart < text.Length)
        {
            tokens.Add(new ReferenceToken(ReferenceTokenKind.Text, textStart, text.Length - textStart, null));
        }

        return tokens;
    }

    /// <summary>The names a text refers to with this sign, each once (ignoring case), in the order they first appear.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The names as first written; empty when the text has no valid reference.</returns>
    public IReadOnlyList<string> ReferencedNames(string text) =>
        [.. Tokenize(text).Where(token => token.Kind == ReferenceTokenKind.Reference).Select(token => token.Name!).Distinct(ReferenceNames.Comparer)];

    /// <summary>Whether a text can hold any reference: every sign starts with <c>$</c>. A quick no for most texts, checked on every key press.</summary>
    /// <param name="text">The text.</param>
    /// <returns><see langword="true"/> when the text is worth reading with <see cref="Tokenize"/>.</returns>
    internal static bool MayRefer(string text) => text.Contains('$', StringComparison.Ordinal);

    /// <summary>Whether a text has this sign at all, valid or not.</summary>
    /// <param name="text">The text.</param>
    /// <returns><see langword="true"/> when the text contains <see cref="Prefix"/> in any case.</returns>
    public bool HasReferences(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Contains(Prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether a text refers to a resource by name with this sign, ignoring case.</summary>
    /// <param name="text">The text.</param>
    /// <param name="name">The resource's name.</param>
    /// <returns><see langword="true"/> when one of the text's references names the resource.</returns>
    public bool RefersTo(string text, string name) =>
        HasReferences(text) && ReferencedNames(text).Contains(name, ReferenceNames.Comparer);

    /// <inheritdoc />
    public override string ToString() => Prefix;
}

/// <summary>What a part of a text is (<see cref="ReferenceSyntax.Tokenize"/>).</summary>
public enum ReferenceTokenKind
{
    /// <summary>Plain text.</summary>
    Text,

    /// <summary>A reference: the sign and a valid name.</summary>
    Reference,

    /// <summary>A sign without a valid name after it, such as <c>$var:</c> alone or <c>$var:1st</c>: an error.</summary>
    Invalid,
}

/// <summary>A part of a text (<see cref="ReferenceSyntax.Tokenize"/>).</summary>
/// <param name="Kind">What the part is.</param>
/// <param name="Start">Where the part starts in the text.</param>
/// <param name="Length">How many characters the part has; for a reference, the sign and the name.</param>
/// <param name="Name">The resource's name, as written, for a <see cref="ReferenceTokenKind.Reference"/>; otherwise <see langword="null"/>.</param>
public readonly record struct ReferenceToken(ReferenceTokenKind Kind, int Start, int Length, string? Name);
