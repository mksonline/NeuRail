namespace NeuRail.Core.Widgets;

/// <summary>
/// A query a widget sends to a data source, such as Data Table's SELECT (C4, owner decision 1, DEC-075). In the workflow
/// file it is plain text. When the widget runs, the engine turns every <c>{{item}}</c>, <c>{{index}}</c> and
/// <c>$var:</c> in it into a named parameter (<c>@p1</c>, <c>@p2</c>, …) and puts the value in
/// <see cref="Parameters"/>: a filled-in value is bound by the data source, never pasted into the query. Check and the
/// run find query properties by this type, and QueryGuard checks them.
/// </summary>
/// <param name="Text">The query; at run time, with parameters in place of the fills.</param>
public sealed record QueryText(string Text)
{
    /// <summary>The <see cref="Descriptors.PropertyDescriptor.ValueType"/> of a query property, by which Check and the engine find it.</summary>
    public const string ValueType = "query";

    private static readonly IReadOnlyDictionary<string, object?> None = new Dictionary<string, object?>();

    /// <summary>The values to bind, by parameter name without <c>@</c>; empty in a workflow file and until the engine fills them in.</summary>
    public IReadOnlyDictionary<string, object?> Parameters { get; init; } = None;

    /// <summary>Whether the query is empty or only spaces.</summary>
    public bool IsEmpty => string.IsNullOrWhiteSpace(Text);

    /// <inheritdoc />
    public override string ToString() => Text ?? string.Empty;
}
