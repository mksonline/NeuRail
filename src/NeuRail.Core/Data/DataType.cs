namespace NeuRail.Core.Data;

/// <summary>
/// A named kind of value that flows between ports, such as <c>text</c>. A port's CLR type maps to exactly one data type,
/// and links need matching data types or a registered <see cref="IDataConverter"/>.
/// </summary>
/// <param name="Id">The data type id used in descriptors, for example <c>text</c>.</param>
/// <param name="ClrType">The .NET type of the values, for example <see cref="string"/>.</param>
/// <param name="Name">The display name, for example <c>Text</c>.</param>
public sealed record DataType(string Id, Type ClrType, string Name);
