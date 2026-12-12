using System.Text;
using Stockroom.Core.Models;

namespace Stockroom.Core.Transfer;

/// <summary>Reads and writes item files, choosing CSV or JSON from the file extension.</summary>
public static class ItemFile
{
    public const string UnsupportedFormatMessage = "Only .csv and .json files can be imported or exported.";

    private static readonly Encoding CsvEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

    private static readonly Encoding JsonEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public static bool IsSupported(string path) => FormatOf(path) is not null;

    public static async Task<ItemFileContents> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        var format = FormatOf(path);
        if (format is null)
        {
            return new ItemFileContents([], [UnsupportedFormatMessage]);
        }

        var text = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        return format == ".csv" ? ItemCsv.Read(text) : ItemJson.Read(text);
    }

    /// <summary>
    /// Writes CSV as UTF-8 with a byte order mark, which Excel needs to show non-ASCII text such as
    /// "Ø 6 mm" correctly, and JSON as UTF-8 without one.
    /// </summary>
    public static Task WriteAsync(string path, IEnumerable<InventoryItem> items, CancellationToken cancellationToken = default)
    {
        var (text, encoding) = FormatOf(path) switch
        {
            ".csv" => (ItemCsv.Write(items), CsvEncoding),
            ".json" => (ItemJson.Write(items), JsonEncoding),
            _ => throw new ArgumentException(UnsupportedFormatMessage, nameof(path)),
        };

        return File.WriteAllTextAsync(path, text, encoding, cancellationToken);
    }

    private static string? FormatOf(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".csv" => ".csv",
            ".json" => ".json",
            _ => null,
        };
}
