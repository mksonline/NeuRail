namespace NeuRail.Core.Data;

/// <summary>
/// Converts values of one data type into another, which makes ports of the two types linkable, for example
/// <c>documents</c> to <c>text</c>. Register converters instead of special-casing widgets.
/// </summary>
public interface IDataConverter
{
    /// <summary>The id of the data type this converter reads.</summary>
    string FromDataType { get; }

    /// <summary>The id of the data type this converter produces.</summary>
    string ToDataType { get; }

    /// <summary>Converts a value.</summary>
    /// <param name="value">A value of <see cref="FromDataType"/>.</param>
    /// <returns>The value as <see cref="ToDataType"/>.</returns>
    object Convert(object value);
}
