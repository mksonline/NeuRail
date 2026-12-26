namespace NeuRail.Core.Data;

/// <summary>
/// The data types and converters an installation knows. Descriptors take their port data types from it, and the
/// canvas uses <see cref="CanLink"/> to accept or refuse links.
/// </summary>
public sealed class DataTypeRegistry
{
    /// <summary>Creates a registry.</summary>
    /// <param name="dataTypes">The data types; ids and CLR types must be unique.</param>
    /// <param name="converters">The converters; each must convert between registered data types, at most one per pair.</param>
    /// <exception cref="ArgumentException">
    /// A data type id or CLR type is registered twice, a converter uses an unknown data type, or two converters connect the
    /// same pair of data types.
    /// </exception>
    public DataTypeRegistry(IEnumerable<DataType> dataTypes, IEnumerable<IDataConverter> converters)
    {
        ArgumentNullException.ThrowIfNull(dataTypes);
        ArgumentNullException.ThrowIfNull(converters);
        DataTypes = [.. dataTypes];
        Converters = [.. converters];

        if (DataTypes.DistinctBy(dataType => dataType.Id).Count() != DataTypes.Count
            || DataTypes.DistinctBy(dataType => dataType.ClrType).Count() != DataTypes.Count)
        {
            throw new ArgumentException("Each data type id and CLR type can be registered only once.", nameof(dataTypes));
        }

        var unknown = Converters.FirstOrDefault(converter => FindById(converter.FromDataType) is null || FindById(converter.ToDataType) is null);
        if (unknown is not null)
        {
            throw new ArgumentException(
                $"The converter from \"{unknown.FromDataType}\" to \"{unknown.ToDataType}\" uses a data type that isn't registered.",
                nameof(converters));
        }

        if (Converters.DistinctBy(converter => (converter.FromDataType, converter.ToDataType)).Count() != Converters.Count)
        {
            throw new ArgumentException("Each pair of data types can have only one converter.", nameof(converters));
        }
    }

    /// <summary>A registry with the built-in data types and converters (<see cref="BuiltInDataTypes"/>).</summary>
    public static DataTypeRegistry Default { get; } =
        new(
            [BuiltInDataTypes.Text, BuiltInDataTypes.Documents, BuiltInDataTypes.Knowledge, BuiltInDataTypes.Answer, BuiltInDataTypes.Table, BuiltInDataTypes.Chart, BuiltInDataTypes.Ontology, BuiltInDataTypes.TableSource, BuiltInDataTypes.Deck, BuiltInDataTypes.File, BuiltInDataTypes.Agent, BuiltInDataTypes.Hub],
            [BuiltInDataTypes.DocumentsToText, BuiltInDataTypes.AnswerToText, BuiltInDataTypes.TableToText, BuiltInDataTypes.ChartToText, BuiltInDataTypes.OntologyToText, BuiltInDataTypes.DeckToText, BuiltInDataTypes.FileToText]);

    /// <summary>The registered data types.</summary>
    public IReadOnlyList<DataType> DataTypes { get; }

    /// <summary>The registered converters.</summary>
    public IReadOnlyList<IDataConverter> Converters { get; }

    /// <summary>Finds the data type of a CLR type.</summary>
    /// <param name="clrType">The port's value type.</param>
    /// <returns>The data type, or <see langword="null"/> when none is registered.</returns>
    public DataType? Find(Type clrType) => DataTypes.FirstOrDefault(dataType => dataType.ClrType == clrType);

    /// <summary>Finds a data type by id.</summary>
    /// <param name="id">The data type id, for example <c>text</c>.</param>
    /// <returns>The data type, or <see langword="null"/> when none is registered.</returns>
    public DataType? FindById(string id) =>
        DataTypes.FirstOrDefault(dataType => string.Equals(dataType.Id, id, StringComparison.Ordinal));

    /// <summary>Returns whether an output of one data type can link to an input of another.</summary>
    /// <param name="fromDataType">The output's data type id.</param>
    /// <param name="toDataType">The input's data type id.</param>
    /// <returns><see langword="true"/> when the types match or a converter connects them.</returns>
    public bool CanLink(string fromDataType, string toDataType) =>
        string.Equals(fromDataType, toDataType, StringComparison.Ordinal) || FindConverter(fromDataType, toDataType) is not null;

    /// <summary>Finds the converter from one data type to another, for example to feed documents into a text input.</summary>
    /// <param name="fromDataType">The data type id of the value.</param>
    /// <param name="toDataType">The data type id it must become.</param>
    /// <returns>The converter, or <see langword="null"/> when none is registered for that pair.</returns>
    public IDataConverter? FindConverter(string fromDataType, string toDataType) =>
        Converters.FirstOrDefault(converter =>
            string.Equals(converter.FromDataType, fromDataType, StringComparison.Ordinal)
            && string.Equals(converter.ToDataType, toDataType, StringComparison.Ordinal));
}
