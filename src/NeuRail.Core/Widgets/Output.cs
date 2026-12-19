namespace NeuRail.Core.Widgets;

/// <summary>An output port. Declare it as <c>[Output("Label")] public Output&lt;T&gt; Name { get; } = new();</c>.</summary>
/// <typeparam name="T">The type of value the port sends.</typeparam>
public sealed class Output<T> : Port
{
    /// <inheritdoc />
    public override Type ValueType => typeof(T);
}
