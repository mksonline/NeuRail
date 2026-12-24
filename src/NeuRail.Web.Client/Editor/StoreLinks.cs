using System.Text.RegularExpressions;
using NeuRail.Core.Data;
using NeuRail.Core.References;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Editor;

/// <summary>A piece of a value's text.</summary>
/// <param name="Text">The text.</param>
/// <param name="Address">What it downloads; <see langword="null"/> for plain text.</param>
public sealed record StoreLinkPiece(string Text, string? Address);

/// <summary>
/// Finds the files of a store that a table's text names, such as a joined row's photo (R6.13), so each can be opened: a
/// cell that is <c>$store:HR/photos/101.jpg</c> and nothing else. A masked cell is text like any other.
/// </summary>
public static partial class StoreLinks
{
    private static readonly string[] Databases = [".db", ".sqlite", ".sqlite3"];

    /// <summary>Splits a table's text into plain text and links.</summary>
    /// <param name="text">The table as text (<see cref="TableToTextConverter"/>).</param>
    /// <returns>The pieces; together they are the text.</returns>
    public static IReadOnlyList<StoreLinkPiece> Pieces(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var pieces = new List<StoreLinkPiece>();
        var at = 0;
        foreach (var (cell, address) in Cell().Matches(text).Select(cell => (cell, Address: AddressOf(cell.Value))).Where(each => each.Address is not null))
        {
            pieces.Add(new StoreLinkPiece(text[at..cell.Index], null));
            pieces.Add(new StoreLinkPiece(cell.Value, address));
            at = cell.Index + cell.Length;
        }

        pieces.Add(new StoreLinkPiece(text[at..], null));
        return pieces;
    }

    // As the server says it (StorePaths.HoldsRows), which knows the database files.
    private static bool HoldsRows(string cell) => TableFiles.CanRead(cell) || Databases.Contains(Path.GetExtension(cell), StringComparer.OrdinalIgnoreCase);

    // A file of rows isn't handed out, since a run masks what it holds, so it is no link.
    private static string? AddressOf(string cell)
    {
        if (ReferenceSyntax.Store.ReferencedNames(cell) is not [var store])
        {
            return null;
        }

        var folder = ReferenceSyntax.Store.Reference(store) + "/";
        return cell.Length > folder.Length && cell.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && !HoldsRows(cell)
            ? NeuRailApi.StoreFileUri(store, cell[folder.Length..])
            : null;
    }

    // A whole cell; one that was cut off has no end, and one with \\ or \| in it names no file.
    [GeneratedRegex(@"(?<=\| )\$store:[^|\\\r\n]+(?= \|)", RegexOptions.CultureInvariant)]
    private static partial Regex Cell();
}
