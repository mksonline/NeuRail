using System.Text;
using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Infrastructure.DocumentStores;

namespace NeuRail.Infrastructure.Parsers;

/// <summary>
/// Reads comma-, semicolon- or tab-separated files (RFC 4180 quoting, R1.56) into a Markdown table, the same shape as a
/// spreadsheet's sheets. The separator is the one of the three that occurs most often in the first line outside quotes.
/// Built in-house: CSV needs no package.
/// </summary>
public sealed class CsvDocumentParser : IDocumentParser
{
    /// <inheritdoc />
    public IReadOnlyList<string> Extensions { get; } = [".csv", ".tsv"];

    /// <inheritdoc />
    public async Task<Document> ParseAsync(Stream content, string fileName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(fileName);
        var raw = await StoreFileReader.DecodeAsync(content, cancellationToken).ConfigureAwait(false);
        var separator = string.Equals(Path.GetExtension(fileName), ".tsv", StringComparison.OrdinalIgnoreCase) ? '\t' : DetectSeparator(raw);
        var text = new DocumentText(ParserLimits.MaxCharacters);
        MarkdownTable.Write(text, Parse(raw, separator, ParserLimits.MaxCharacters));
        return new Document(fileName, text.ToString());
    }

    /// <summary>Picks <c>,</c>, <c>;</c> or a tab, whichever occurs most in the first line outside quotes (<c>,</c> on a tie or none).</summary>
    internal static char DetectSeparator(string raw)
    {
        int commas = 0, semicolons = 0, tabs = 0;
        var quoted = false;
        foreach (var character in raw)
        {
            if (character == '"')
            {
                quoted = !quoted;
            }
            else if (!quoted && character is '\n' or '\r')
            {
                break;
            }
            else if (!quoted)
            {
                commas += character == ',' ? 1 : 0;
                semicolons += character == ';' ? 1 : 0;
                tabs += character == '\t' ? 1 : 0;
            }
        }

        return semicolons > commas && semicolons >= tabs ? ';' : tabs > commas && tabs > semicolons ? '\t' : ',';
    }

    /// <summary>
    /// Splits the text into rows of cells, leaving out blank rows; stops after <paramref name="maxCharacters"/> characters
    /// of cells, or once it has <paramref name="maxRows"/> rows, so a long file isn't read past what is kept.
    /// </summary>
    internal static List<IReadOnlyList<string>> Parse(string raw, char separator, int maxCharacters, int maxRows = int.MaxValue)
    {
        var rows = new List<IReadOnlyList<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        var total = 0;
        for (var index = 0; index < raw.Length && total < maxCharacters && rows.Count < maxRows; index++)
        {
            var character = raw[index];
            if (quoted)
            {
                if (character == '"' && index + 1 < raw.Length && raw[index + 1] == '"')
                {
                    cell.Append('"');
                    index++;
                }
                else if (character == '"')
                {
                    quoted = false;
                }
                else
                {
                    cell.Append(character);
                }
            }
            else if (character == '"' && cell.Length == 0)
            {
                quoted = true;
            }
            else if (character == separator)
            {
                total += EndCell(row, cell);
            }
            else if (character is '\r' or '\n')
            {
                if (character == '\r' && index + 1 < raw.Length && raw[index + 1] == '\n')
                {
                    index++;
                }

                total += EndCell(row, cell);
                AddRow(rows, row);
                row = [];
            }
            else
            {
                cell.Append(character);
            }
        }

        if ((cell.Length > 0 || row.Count > 0) && rows.Count < maxRows)
        {
            EndCell(row, cell);
            AddRow(rows, row);
        }

        return rows;
    }

    /// <summary>
    /// Counts the rows <see cref="Parse"/> gives for the whole text, blank ones left out, and keeps none: how many rows a
    /// file has when a read stopped at its cap.
    /// </summary>
    internal static int CountRows(string raw, char separator)
    {
        // As Parse reads it: a quote opens a cell only at its start, and a row counts when a cell holds more than spaces.
        var (count, quoted, isCellEmpty, isRowFilled) = (0, false, true, false);
        for (var index = 0; index < raw.Length; index++)
        {
            var character = raw[index];
            if (quoted)
            {
                if (character == '"' && index + 1 < raw.Length && raw[index + 1] == '"')
                {
                    (isCellEmpty, isRowFilled) = (false, true);
                    index++;
                }
                else if (character == '"')
                {
                    quoted = false;
                }
                else
                {
                    isCellEmpty = false;
                    isRowFilled |= !char.IsWhiteSpace(character);
                }
            }
            else if (character == '"' && isCellEmpty)
            {
                quoted = true;
            }
            else if (character == separator)
            {
                isCellEmpty = true;
            }
            else if (character is '\r' or '\n')
            {
                count += isRowFilled ? 1 : 0;
                (isCellEmpty, isRowFilled) = (true, false);
            }
            else
            {
                isCellEmpty = false;
                isRowFilled |= !char.IsWhiteSpace(character);
            }
        }

        return count + (isRowFilled ? 1 : 0);
    }

    private static void AddRow(List<IReadOnlyList<string>> rows, List<string> row)
    {
        if (!row.All(string.IsNullOrWhiteSpace))
        {
            rows.Add(row);
        }
    }

    private static int EndCell(List<string> row, StringBuilder cell)
    {
        row.Add(cell.ToString());
        var length = cell.Length;
        cell.Clear();
        return length + 1;
    }
}
