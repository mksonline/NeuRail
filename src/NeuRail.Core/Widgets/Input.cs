namespace NeuRail.Core.Widgets;

/// <summary>An input port. Declare it as <c>[Input("Label")] public Input&lt;T&gt; Name { get; } = new();</c>.</summary>
/// <typeparam name="T">The type of value the port receives.</typeparam>
public sealed class Input<T> : Port, IInputPort
{
    /// <inheritdoc />
    public override Type ValueType => typeof(T);

    bool IInputPort.HasValue(IWidgetContext context) => context.GetAll(this).Count > 0;
}
