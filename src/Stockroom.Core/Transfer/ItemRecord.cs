namespace Stockroom.Core.Transfer;

/// <summary>
/// One item as it appears in an import or export file. There is no id: items are matched by SKU.
/// <paramref name="QuantityOnHand"/> becomes the opening balance of a new item and is ignored for
/// one that already exists, because stock only changes through recorded movements.
/// </summary>
public sealed record ItemRecord(string Sku, string Name, string Category, int QuantityOnHand, int ReorderLevel, decimal UnitCost);

/// <summary>What was read from a file. Nothing should be imported unless <see cref="Errors"/> is empty.</summary>
public sealed record ItemFileContents(IReadOnlyList<ItemRecord> Records, IReadOnlyList<string> Errors)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>What to do with a row whose SKU is already in the stockroom.</summary>
public enum ExistingSkuHandling
{
    /// <summary>Leave the stored item exactly as it is.</summary>
    Skip,

    /// <summary>Replace the stored item's name, category, reorder level and unit cost. Quantity is kept.</summary>
    UpdateDetails,
}

/// <summary>How an import went. <see cref="Failed"/> holds one message per row that could not be saved.</summary>
public sealed record ImportSummary(int Added, int Updated, int Skipped, IReadOnlyList<string> Failed);
