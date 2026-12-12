using Stockroom.Core.Models;
using Stockroom.Core.Services;
using Stockroom.Presentation.Services;

namespace Stockroom.Presentation.Undo;

/// <summary>
/// A new item was saved. Undo deletes it and keeps what it deleted, including any stock received
/// since, so Redo puts back exactly that. If stock has moved since the opening balance, Undo asks
/// first, because it would delete that history too.
/// </summary>
public sealed class ItemAdded(InventoryItem item, IDialogService dialogs) : IUndoableChange
{
    private RemovedItem _removed = new(item, []);

    public string Description => $"add {item.Name}";

    public async Task<bool> ConfirmUndoAsync(InventoryService inventory)
    {
        var movements = await inventory.GetMovementsAsync(item.Id);
        var openingBalances = item.QuantityOnHand > 0 ? 1 : 0;
        return movements.Count <= openingBalances
            || dialogs.Confirm(
                "Undo add",
                $"{item.Name} has stock movements since it was added. Undoing the add deletes the item and its whole stock history. Undo anyway?");
    }

    public async Task<string?> UndoAsync(InventoryService inventory)
    {
        var result = await inventory.RemoveItemAsync(item.Id);
        if (!result.Succeeded)
        {
            return result.Error;
        }

        _removed = result.Value!;
        return null;
    }

    public async Task<string?> RedoAsync(InventoryService inventory) =>
        (await inventory.RestoreItemAsync(_removed)).Error;
}

/// <summary>An item and its stock history were deleted. Undo puts both back with the same id.</summary>
public sealed class ItemDeleted(RemovedItem removed) : IUndoableChange
{
    private RemovedItem _removed = removed;

    public string Description => $"delete {_removed.Item.Name}";

    public async Task<string?> UndoAsync(InventoryService inventory) =>
        (await inventory.RestoreItemAsync(_removed)).Error;

    public async Task<string?> RedoAsync(InventoryService inventory)
    {
        var result = await inventory.RemoveItemAsync(_removed.Item.Id);
        if (!result.Succeeded)
        {
            return result.Error;
        }

        _removed = result.Value!;
        return null;
    }
}

/// <summary>
/// An item's details were edited. Undo and Redo save the details from before and after; quantity on
/// hand is left alone, as it is for every save, so stock moved in between is not lost.
/// </summary>
public sealed class ItemEdited(InventoryItem before, InventoryItem after) : IUndoableChange
{
    public string Description => before.Name == after.Name ? $"edit {after.Name}" : $"rename {before.Name} to {after.Name}";

    public async Task<string?> UndoAsync(InventoryService inventory) =>
        (await inventory.UpdateItemAsync(before)).Error;

    public async Task<string?> RedoAsync(InventoryService inventory) =>
        (await inventory.UpdateItemAsync(after)).Error;
}
