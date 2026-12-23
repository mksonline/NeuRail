namespace NeuRail.Web.Client.Api;

/// <summary>Asks for what NeuRail knows by itself of the table or file a widget reads (R6.7).</summary>
/// <param name="Source">A database credential's name, or <c>$store:Name</c>.</param>
/// <param name="Table">For a database: the table or view.</param>
/// <param name="Query">For a database, instead of a table: a <c>SELECT</c>, read only for the tables it names; it never runs.</param>
/// <param name="Path">For a store: the CSV or Excel file.</param>
/// <param name="Sheet">For an Excel file: the sheet; the first one when empty.</param>
public sealed record SourceDescriptionRequestDto(string Source, string? Table = null, string? Query = null, string? Path = null, string? Sheet = null);
