using Stockroom.Core.Models;
using Stockroom.Core.Persistence;
using Stockroom.Core.Transfer;

namespace Stockroom.Core.Services;

/// <summary>
/// The business rules. View models call this, never the repository directly, so every rule is
/// enforced in one place no matter which screen triggers the change.
/// </summary>
public sealed class InventoryService(IInventoryRepository repository, TimeProvider clock)
{
    public const string OpeningBalanceReason = "Opening balance";

    public Task<IReadOnlyList<InventoryItem>> GetItemsAsync(CancellationToken cancellationToken = default) =>
        repository.GetItemsAsync(cancellationToken);

    public Task<InventoryItem?> GetItemAsync(Guid id, CancellationToken cancellationToken = default) =>
        repository.GetItemAsync(id, cancellationToken);

    public Task<IReadOnlyList<StockMovement>> GetMovementsAsync(Guid itemId, CancellationToken cancellationToken = default) =>
        repository.GetMovementsAsync(itemId, cancellationToken);

    public Task<bool> DeleteItemAsync(Guid id, CancellationToken cancellationToken = default) =>
        repository.DeleteItemAsync(id, cancellationToken);

    /// <summary>
    /// Deletes an item and its stock history and returns both, so the delete can be undone with
    /// <see cref="RestoreItemAsync"/>.
    /// </summary>
    public async Task<OperationResult<RemovedItem>> RemoveItemAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var item = await repository.GetItemAsync(id, cancellationToken).ConfigureAwait(false);
        if (item is null)
        {
            return OperationResult<RemovedItem>.Fail("This item no longer exists.");
        }

        var movements = await repository.GetMovementsAsync(id, cancellationToken).ConfigureAwait(false);
        await repository.DeleteItemAsync(id, cancellationToken).ConfigureAwait(false);
        return OperationResult<RemovedItem>.Ok(new RemovedItem(item, movements));
    }

    /// <summary>
    /// Puts back an item removed by <see cref="RemoveItemAsync"/>, with the same id, quantity and
    /// stock history. Fails if the item is already there or another item has taken its SKU since.
    /// </summary>
    public Task<OperationResult<InventoryItem>> RestoreItemAsync(RemovedItem removed, CancellationToken cancellationToken = default)
    {
        var item = removed.Item;
        return repository.UpdateAsync(items =>
        {
            if (items.Any(i => i.Id == item.Id))
            {
                return Unchanged(OperationResult<InventoryItem>.Fail($"{item.Name} is already in the stockroom."));
            }

            if (items.Any(i => string.Equals(i.Sku, item.Sku, StringComparison.OrdinalIgnoreCase)))
            {
                return Unchanged(OperationResult<InventoryItem>.Fail(
                    $"SKU {item.Sku} is now used by another item.", nameof(InventoryItem.Sku)));
            }

            return new ItemChange<OperationResult<InventoryItem>>(
                OperationResult<InventoryItem>.Ok(item), item) { MoreMovements = removed.Movements };
        }, cancellationToken);
    }

    /// <summary>
    /// Creates or updates an item. SKUs must be unique (ignoring case). For an existing item the
    /// stored quantity is kept: quantity only changes through <see cref="AdjustStockAsync"/>.
    /// A new item's starting quantity is recorded as an opening-balance movement. The SKU check and
    /// the save happen as one step, so two saves at once can't both claim the same SKU.
    /// <paramref name="isNew"/> says whether the caller is creating the item or updating one it
    /// loaded. An update fails if the item is gone (another process may have deleted it), instead
    /// of creating it again with no quantity and no history.
    /// </summary>
    public Task<OperationResult<InventoryItem>> SaveItemAsync(
        InventoryItem item, bool isNew, CancellationToken cancellationToken = default)
    {
        var normalized = Normalize(item);
        return repository.UpdateAsync(items => PlanSave(items, normalized, isNew), cancellationToken);
    }

    private static InventoryItem Normalize(InventoryItem item) =>
        item with { Sku = item.Sku.Trim(), Name = item.Name.Trim(), Category = item.Category.Trim() };

    /// <summary>The checks and changes behind <see cref="SaveItemAsync"/>, against the given items.</summary>
    private ItemChange<OperationResult<InventoryItem>> PlanSave(
        IReadOnlyList<InventoryItem> items, InventoryItem normalized, bool isNew)
    {
        if (items.Any(i => i.Id != normalized.Id && string.Equals(i.Sku, normalized.Sku, StringComparison.OrdinalIgnoreCase)))
        {
            return Unchanged(OperationResult<InventoryItem>.Fail(
                $"SKU {normalized.Sku} is already used by another item.", nameof(InventoryItem.Sku)));
        }

        var existing = items.FirstOrDefault(i => i.Id == normalized.Id);
        if (!isNew && existing is null)
        {
            return Unchanged(OperationResult<InventoryItem>.Fail("This item no longer exists."));
        }

        if (existing is not null)
        {
            var updated = normalized with { QuantityOnHand = existing.QuantityOnHand };
            return new ItemChange<OperationResult<InventoryItem>>(OperationResult<InventoryItem>.Ok(updated), updated);
        }

        if (normalized.QuantityOnHand < 0)
        {
            return Unchanged(OperationResult<InventoryItem>.Fail(
                "Starting quantity cannot be negative.", nameof(InventoryItem.QuantityOnHand)));
        }

        var opening = normalized.QuantityOnHand > 0
            ? new StockMovement(normalized.Id, normalized.QuantityOnHand, OpeningBalanceReason, clock.GetUtcNow())
            : null;
        return new ItemChange<OperationResult<InventoryItem>>(OperationResult<InventoryItem>.Ok(normalized), normalized, opening);
    }

    /// <summary>
    /// Adds the records as new items, each with its quantity as an opening balance, by the same rules
    /// as the editor's save. A record whose SKU is already stored is skipped or updates that item's
    /// details, as <paramref name="existing"/> says; its quantity is never changed by an import.
    /// Records should come from a file read without errors. A row that still breaks a rule, for
    /// example because another process took the SKU a moment earlier, is reported in
    /// <see cref="ImportSummary.Failed"/> and the rest carry on. Every row is checked and saved in
    /// one write, so an error while writing, such as a full disk, saves none of them.
    /// </summary>
    public Task<ImportSummary> ImportAsync(
        IReadOnlyList<ItemRecord> records, ExistingSkuHandling existing, CancellationToken cancellationToken = default) =>
        repository.UpdateAsync(items =>
        {
            // The store as it will be once the rows so far are applied, so later rows are checked against earlier ones.
            var working = items.ToList();
            var changed = new Dictionary<Guid, InventoryItem>();
            var movements = new List<StockMovement>();
            int added = 0, updated = 0, skipped = 0;
            var failed = new List<string>();

            foreach (var record in records)
            {
                var current = working.FirstOrDefault(i => string.Equals(i.Sku, record.Sku, StringComparison.OrdinalIgnoreCase));
                InventoryItem item;
                if (current is not null)
                {
                    if (existing == ExistingSkuHandling.Skip)
                    {
                        skipped++;
                        continue;
                    }

                    item = current with
                    {
                        Name = record.Name,
                        Category = record.Category,
                        ReorderLevel = record.ReorderLevel,
                        UnitCost = record.UnitCost,
                    };
                }
                else
                {
                    item = new InventoryItem
                    {
                        Sku = record.Sku,
                        Name = record.Name,
                        Category = record.Category,
                        QuantityOnHand = record.QuantityOnHand,
                        ReorderLevel = record.ReorderLevel,
                        UnitCost = record.UnitCost,
                    };
                }

                var change = PlanSave(working, Normalize(item), isNew: current is null);
                if (!change.Result.Succeeded)
                {
                    failed.Add($"{record.Sku}: {change.Result.Error}");
                    continue;
                }

                var saved = change.Item!;
                var index = working.FindIndex(i => i.Id == saved.Id);
                if (index >= 0)
                {
                    working[index] = saved;
                    updated++;
                }
                else
                {
                    working.Add(saved);
                    added++;
                }

                changed[saved.Id] = saved;
                if (change.Movement is not null)
                {
                    movements.Add(change.Movement);
                }
            }

            var summary = new ImportSummary(added, updated, skipped, failed);
            return new ItemChange<ImportSummary>(summary) { MoreItems = [.. changed.Values], MoreMovements = movements };
        }, cancellationToken);

    /// <summary>
    /// Like <see cref="SaveItemAsync"/> for an item that must already exist. Fails instead of
    /// creating it again if it was deleted in the meantime.
    /// </summary>
    public Task<OperationResult<InventoryItem>> UpdateItemAsync(InventoryItem item, CancellationToken cancellationToken = default) =>
        SaveItemAsync(item, isNew: false, cancellationToken);

    /// <summary>
    /// Receives (positive <paramref name="quantityChange"/>) or issues (negative) stock and records
    /// the movement. Stock on hand can never go below zero. The balance check and the write happen
    /// as one step, so overlapping adjustments can't both pass the check or overwrite each other.
    /// </summary>
    public async Task<OperationResult<InventoryItem>> AdjustStockAsync(
        Guid itemId, int quantityChange, string reason, CancellationToken cancellationToken = default)
    {
        if (quantityChange == 0)
        {
            return OperationResult<InventoryItem>.Fail("Enter a quantity other than zero.");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return OperationResult<InventoryItem>.Fail("Give a reason for the adjustment.");
        }

        var trimmedReason = reason.Trim();
        return await repository.UpdateAsync(items =>
        {
            var item = items.FirstOrDefault(i => i.Id == itemId);
            if (item is null)
            {
                return Unchanged(OperationResult<InventoryItem>.Fail("This item no longer exists."));
            }

            if (item.QuantityOnHand + quantityChange < 0)
            {
                return Unchanged(OperationResult<InventoryItem>.Fail(
                    $"Only {item.QuantityOnHand} on hand, so {-quantityChange} cannot be issued."));
            }

            var updated = item with { QuantityOnHand = item.QuantityOnHand + quantityChange };
            var movement = new StockMovement(itemId, quantityChange, trimmedReason, clock.GetUtcNow());
            return new ItemChange<OperationResult<InventoryItem>>(OperationResult<InventoryItem>.Ok(updated), updated, movement);
        }, cancellationToken).ConfigureAwait(false);
    }

    private static ItemChange<OperationResult<InventoryItem>> Unchanged(OperationResult<InventoryItem> result) => new(result);
}
