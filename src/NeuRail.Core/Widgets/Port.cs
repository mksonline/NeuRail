namespace NeuRail.Core.Widgets;

/// <summary>A typed connection point on a widget: the base of <see cref="Input{T}"/> and <see cref="Output{T}"/>.</summary>
public abstract class Port
{
    private protected Port()
    {
    }

    /// <summary>The port id: the property name in camelCase, for example <c>prompt</c>. Set when the widget is created.</summary>
    public string Id { get; internal set; } = string.Empty;

    /// <summary>The CLR type of the values the port carries.</summary>
    public abstract Type ValueType { get; }

    /// <inheritdoc />
    public override string ToString() => Id;
}

/// <summary>Lets <see cref="WidgetBase"/> check an input of any value type for a value.</summary>
internal interface IInputPort
{
    /// <summary>Returns whether the context has at least one value for this port.</summary>
    /// <param name="context">The running widget's context.</param>
    /// <returns><see langword="true"/> when at least one value is linked.</returns>
    bool HasValue(IWidgetContext context);
}
