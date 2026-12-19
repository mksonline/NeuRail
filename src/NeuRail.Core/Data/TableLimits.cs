namespace NeuRail.Core.Data;

/// <summary>The limits every <see cref="Table"/> keeps to, so a table can't grow past what a run and a preview can hold.</summary>
public static class TableLimits
{
    /// <summary>The most rows a table holds.</summary>
    public const int MaxRows = 10_000;

    /// <summary>The most columns a table holds.</summary>
    public const int MaxColumns = 100;

    /// <summary>The longest text cell, in characters.</summary>
    public const int MaxCellLength = 4_000;

    /// <summary>The longest table or column name, in characters.</summary>
    public const int MaxNameLength = 64;

    /// <summary>The most rows a table's text form shows (<see cref="BuiltInDataTypes.TableToText"/>), such as when it is linked to a prompt.</summary>
    public const int TextRows = 200;
}
