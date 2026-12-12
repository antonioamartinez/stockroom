using Stockroom.Core.Models;

namespace Stockroom.Core.Persistence;

public interface IInventoryRepository
{
    Task<IReadOnlyList<InventoryItem>> GetItemsAsync(CancellationToken cancellationToken = default);

    Task<InventoryItem?> GetItemAsync(Guid id, CancellationToken cancellationToken = default);

    Task UpsertItemAsync(InventoryItem item, CancellationToken cancellationToken = default);

    Task<bool> DeleteItemAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StockMovement>> GetMovementsAsync(Guid itemId, CancellationToken cancellationToken = default);

    /// <summary>Saves the item's new quantity and the movement that explains it as one write.</summary>
    Task ApplyMovementAsync(InventoryItem updatedItem, StockMovement movement, CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks and changes stock as one step. <paramref name="decide"/> sees the current items and
    /// returns what to save, if anything; no other write can land between that check and the save.
    /// Rules that read before they write (stock never below zero, unique SKUs) must go through here.
    /// </summary>
    Task<T> UpdateAsync<T>(Func<IReadOnlyList<InventoryItem>, ItemChange<T>> decide, CancellationToken cancellationToken = default);
}

/// <summary>
/// What <see cref="IInventoryRepository.UpdateAsync{T}"/> should save. A null
/// <paramref name="Item"/> with no <see cref="MoreItems"/> saves nothing and just returns
/// <paramref name="Result"/>.
/// </summary>
public sealed record ItemChange<T>(T Result, InventoryItem? Item = null, StockMovement? Movement = null)
{
    /// <summary>Further items to save in the same write, such as the rest of an import.</summary>
    public IReadOnlyList<InventoryItem> MoreItems { get; init; } = [];

    /// <summary>Further movements to record in the same write.</summary>
    public IReadOnlyList<StockMovement> MoreMovements { get; init; } = [];
}
