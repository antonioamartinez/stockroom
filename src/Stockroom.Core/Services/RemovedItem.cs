using Stockroom.Core.Models;

namespace Stockroom.Core.Services;

/// <summary>An item as it was when it was deleted, with the stock history that went with it.</summary>
public sealed record RemovedItem(InventoryItem Item, IReadOnlyList<StockMovement> Movements);
