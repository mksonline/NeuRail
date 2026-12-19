namespace NeuRail.Core.Ontology.Serialization;

/// <summary>How a scalar was written, which decides how a value is typed when its key doesn't say.</summary>
internal enum ScalarKind
{
    /// <summary>A YAML plain scalar: untyped text.</summary>
    Plain,

    /// <summary>A YAML quoted or block scalar, or a JSON string: always text.</summary>
    Quoted,

    /// <summary>A JSON number.</summary>
    Number,

    /// <summary>A JSON <c>true</c> or <c>false</c>.</summary>
    Boolean,

    /// <summary>A JSON <c>null</c>.</summary>
    Null,
}

/// <summary>A part of a document as read, before it is typed: the same tree for YAML and JSON.</summary>
/// <param name="Span">Where it is written.</param>
internal abstract record Node(OntologySpan Span);

/// <summary>A scalar.</summary>
internal sealed record ScalarNode(string Text, ScalarKind Kind, OntologySpan Span) : Node(Span)
{
    /// <summary>Whether it means no value: a JSON null, or a YAML plain <c>null</c>, <c>~</c> or nothing.</summary>
    public bool IsNull => Kind == ScalarKind.Null || (Kind == ScalarKind.Plain && Text is "" or "~" or "null" or "Null" or "NULL");
}

/// <summary>A list.</summary>
internal sealed record SequenceNode(IReadOnlyList<Node> Items, OntologySpan Span) : Node(Span);

/// <summary>A mapping, its entries in order; keys may repeat here (the binder reports it).</summary>
internal sealed record MappingNode(IReadOnlyList<(ScalarNode Key, Node Value)> Entries, OntologySpan Span) : Node(Span);
