using Stockroom.Core.Services;

namespace Stockroom.Presentation.Undo;

/// <summary>
/// One change the user made to the inventory that can be taken back and made again. Each method
/// returns null when it worked, or the reason it could not, such as the SKU now being taken.
/// </summary>
public interface IUndoableChange
{
    /// <summary>What the change did, in a few words, for the Undo and Redo tooltips ("delete M6 nut").</summary>
    string Description { get; }

    Task<string?> UndoAsync(InventoryService inventory);

    /// <summary>
    /// Asked before <see cref="UndoAsync"/>. False means the user chose not to undo, and the change
    /// stays where it is. Most changes need no question.
    /// </summary>
    Task<bool> ConfirmUndoAsync(InventoryService inventory) => Task.FromResult(true);

    Task<string?> RedoAsync(InventoryService inventory);
}
