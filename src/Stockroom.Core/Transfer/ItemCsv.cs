using System.Globalization;
using System.Text;
using Stockroom.Core.Models;

namespace Stockroom.Core.Transfer;

/// <summary>
/// Reads and writes items as CSV (RFC 4180: comma separated, fields with commas, quotes or line
/// breaks in double quotes, quotes doubled). Numbers use the invariant culture so a file means the
/// same thing on every machine. The first line names the columns; Sku and Name are required and
/// the rest default to empty or zero.
/// </summary>
public static class ItemCsv
{
    public static readonly IReadOnlyList<string> Columns =
        ["Sku", "Name", "Category", "QuantityOnHand", "ReorderLevel", "UnitCost"];

    // A spreadsheet treats a cell starting with one of these as a formula. Export prefixes such a
    // cell with an apostrophe so opening the file never runs anything, and import removes it again.
    // A cell that already starts with an apostrophe gets one too, so import always removes exactly
    // the one export added and "'=x" comes back as "'=x", not "=x".
    private const string FormulaStarts = "=+-@\t\r";

    public static string Write(IEnumerable<InventoryItem> items)
    {
        var text = new StringBuilder();
        text.AppendJoin(',', Columns).Append("\r\n");
        foreach (var item in items)
        {
            string[] cells =
            [
                item.Sku,
                item.Name,
                item.Category,
                item.QuantityOnHand.ToString(CultureInfo.InvariantCulture),
                item.ReorderLevel.ToString(CultureInfo.InvariantCulture),
                item.UnitCost.ToString(CultureInfo.InvariantCulture),
            ];
            text.AppendJoin(',', cells.Select(Escape)).Append("\r\n");
        }

        return text.ToString();
    }

    public static ItemFileContents Read(string text)
    {
        var errors = new List<string>();
        var rows = Split(text, errors);
        if (errors.Count > 0)
        {
            return new ItemFileContents([], errors);
        }

        if (rows.Count == 0)
        {
            return new ItemFileContents([], ["The file is empty. The first line must name the columns: " + string.Join(",", Columns) + "."]);
        }

        var (headerLine, header) = rows[0];
        var columnIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < header.Count; i++)
        {
            var name = header[i].Trim();
            var known = Columns.FirstOrDefault(c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase));
            if (known is null)
            {
                errors.Add($"Line {headerLine}: unknown column \"{name}\". The columns are {string.Join(", ", Columns)}.");
            }
            else if (!columnIndex.TryAdd(known, i))
            {
                errors.Add($"Line {headerLine}: column {known} appears twice.");
            }
        }

        foreach (var required in new[] { "Sku", "Name" })
        {
            if (!columnIndex.ContainsKey(required))
            {
                errors.Add($"Line {headerLine}: the {required} column is missing.");
            }
        }

        if (errors.Count > 0)
        {
            return new ItemFileContents([], errors);
        }

        var records = new ItemRecordValidator();
        foreach (var (line, cells) in rows.Skip(1))
        {
            if (cells.Count != header.Count)
            {
                records.AddError(line, $"Expected {header.Count} values, one per column, but found {cells.Count}.");
                continue;
            }

            string Cell(string column) => columnIndex.TryGetValue(column, out var index) ? Unescape(cells[index]) : "";
            records.Add(
                line,
                Cell("Sku"),
                Cell("Name"),
                Cell("Category"),
                Cell("QuantityOnHand"),
                Cell("ReorderLevel"),
                Cell("UnitCost"));
        }

        return records.ToContents("Line");
    }

    private static string Escape(string value)
    {
        if (value.Length > 0 && (FormulaStarts.Contains(value[0]) || value[0] == '\''))
        {
            value = "'" + value;
        }

        return value.IndexOfAny([',', '"', '\r', '\n']) >= 0
            ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : value;
    }

    private static string Unescape(string value) =>
        value.Length > 1 && value[0] == '\'' && (FormulaStarts.Contains(value[1]) || value[1] == '\'') ? value[1..] : value;

    /// <summary>Splits the text into rows of cells, skipping blank lines. Each row keeps the line it started on.</summary>
    private static List<(int Line, List<string> Cells)> Split(string text, List<string> errors)
    {
        var rows = new List<(int, List<string>)>();
        var cells = new List<string>();
        var cell = new StringBuilder();
        var line = 1;
        var rowStart = 1;
        var inQuotes = false;
        var quotedCell = false;

        void EndCell()
        {
            cells.Add(cell.ToString());
            cell.Clear();
            quotedCell = false;
        }

        void EndRow()
        {
            EndCell();
            if (cells.Count > 1 || cells[0].Length > 0)
            {
                rows.Add((rowStart, cells));
            }

            cells = [];
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    inQuotes = false;
                }
                else
                {
                    if (c == '\n')
                    {
                        line++;
                    }

                    cell.Append(c);
                }
            }
            else if (c == '"' && cell.Length == 0 && !quotedCell)
            {
                inQuotes = true;
                quotedCell = true;
            }
            else if (c == '"')
            {
                errors.Add($"Line {line}: a quote inside a value must be doubled and the whole value quoted.");
                return [];
            }
            else if (c == ',')
            {
                EndCell();
            }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                EndRow();
                line++;
                rowStart = line;
            }
            else if (quotedCell)
            {
                errors.Add($"Line {line}: nothing may follow the closing quote of a value except a comma or the end of the line.");
                return [];
            }
            else
            {
                cell.Append(c);
            }
        }

        if (inQuotes)
        {
            errors.Add($"Line {rowStart}: a quoted value is never closed.");
            return [];
        }

        EndRow();
        return rows;
    }
}
