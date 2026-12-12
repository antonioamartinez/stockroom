using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Stockroom.Core.Models;

namespace Stockroom.Core.Transfer;

/// <summary>
/// Reads and writes items as a JSON array of objects with the same fields as the CSV columns, in
/// camelCase: <c>sku</c>, <c>name</c>, <c>category</c>, <c>quantityOnHand</c>, <c>reorderLevel</c>,
/// <c>unitCost</c>. An unknown property is an error rather than something silently dropped.
/// </summary>
public static class ItemJson
{
    private static readonly JsonSerializerOptions WriteOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private static readonly JsonSerializerOptions ReadOptions = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        NumberHandling = JsonNumberHandling.Strict,
    };

    public static string Write(IEnumerable<InventoryItem> items) =>
        JsonSerializer.Serialize(
            items.Select(i => new JsonItem(i.Sku, i.Name, i.Category, i.QuantityOnHand, i.ReorderLevel, i.UnitCost)).ToList(),
            WriteOptions);

    public static ItemFileContents Read(string text)
    {
        List<JsonItem?>? items;
        try
        {
            items = JsonSerializer.Deserialize<List<JsonItem?>>(text, ReadOptions);
        }
        catch (JsonException ex)
        {
            return new ItemFileContents([], [$"The file is not a JSON array of items. {ex.Message}"]);
        }

        if (items is null)
        {
            return new ItemFileContents([], ["The file must hold a JSON array of items, not null."]);
        }

        var records = new ItemRecordValidator();
        for (var i = 0; i < items.Count; i++)
        {
            var position = i + 1;
            if (items[i] is not { } item)
            {
                records.AddError(position, "Expected an object, found null.");
                continue;
            }

            records.Add(
                position,
                item.Sku,
                item.Name,
                item.Category,
                item.QuantityOnHand?.ToString(CultureInfo.InvariantCulture),
                item.ReorderLevel?.ToString(CultureInfo.InvariantCulture),
                item.UnitCost?.ToString(CultureInfo.InvariantCulture));
        }

        return records.ToContents("Item");
    }

    private sealed record JsonItem(string? Sku, string? Name, string? Category, int? QuantityOnHand, int? ReorderLevel, decimal? UnitCost);
}
