namespace NeuRail.Core.Runs;

/// <summary>
/// A parameter the engine bound to a query (C4, DEC-075): its name in the query and a preview of its value, as the
/// Step tab shows it, so it is plain that the value was bound beside the query, not pasted into it.
/// </summary>
/// <param name="Name">The parameter as the query writes it, such as <c>@p1</c>.</param>
/// <param name="Filled">What filled it, as written in the widget, such as <c>{{item}}</c>.</param>
/// <param name="Value">A preview of its value, redacted and cut like other previews.</param>
public sealed record ParameterPreview(string Name, string Filled, string Value);
