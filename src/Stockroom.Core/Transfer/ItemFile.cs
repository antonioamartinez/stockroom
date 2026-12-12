using Stockroom.Core.Models;

namespace Stockroom.Core.Transfer;

/// <summary>Reads and writes item files, choosing CSV or JSON from the file extension.</summary>
public static class ItemFile
{
    public const string UnsupportedFormatMessage = "Only .csv and .json files can be imported or exported.";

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

    public static Task WriteAsync(string path, IEnumerable<InventoryItem> items, CancellationToken cancellationToken = default)
    {
        var text = FormatOf(path) switch
        {
            ".csv" => ItemCsv.Write(items),
            ".json" => ItemJson.Write(items),
            _ => throw new ArgumentException(UnsupportedFormatMessage, nameof(path)),
        };

        return File.WriteAllTextAsync(path, text, cancellationToken);
    }

    private static string? FormatOf(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".csv" => ".csv",
            ".json" => ".json",
            _ => null,
        };
}
