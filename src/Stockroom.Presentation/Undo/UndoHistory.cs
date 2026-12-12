using Stockroom.Core.Services;

namespace Stockroom.Presentation.Undo;

/// <summary>
/// The app's undo and redo stacks for item adds, edits and deletes. One instance lives for the
/// whole app, so the history survives moving between pages. Recording a new change clears Redo.
/// A change that can no longer be undone or redone (another item took its SKU, or the item is gone)
/// is dropped from the history, so one stuck change never blocks the ones behind it.
/// </summary>
public sealed class UndoHistory(InventoryService inventory)
{
    /// <summary>How many changes Undo can go back. The oldest are forgotten first.</summary>
    public const int Capacity = 100;

    private readonly LinkedList<IUndoableChange> _undo = new();
    private readonly Stack<IUndoableChange> _redo = new();

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    /// <summary>What Undo would take back, or null.</summary>
    public string? NextUndo => _undo.Last?.Value.Description;

    /// <summary>What Redo would make again, or null.</summary>
    public string? NextRedo => _redo.TryPeek(out var change) ? change.Description : null;

    public void Record(IUndoableChange change)
    {
        _undo.AddLast(change);
        if (_undo.Count > Capacity)
        {
            _undo.RemoveFirst();
        }

        _redo.Clear();
    }

    /// <returns>
    /// Null when the last change was undone or the user chose not to undo it, otherwise why it could
    /// not be. If undoing throws, the change goes back on the history before the exception is passed on.
    /// </returns>
    public async Task<string?> UndoAsync()
    {
        if (_undo.Last?.Value is not { } change || !await change.ConfirmUndoAsync(inventory))
        {
            return null;
        }

        _undo.RemoveLast();
        string? error;
        try
        {
            error = await change.UndoAsync(inventory);
        }
        catch
        {
            // For a delete this change holds the only copy of the item, so it must not be lost.
            _undo.AddLast(change);
            throw;
        }

        if (error is null)
        {
            _redo.Push(change);
        }

        return error;
    }

    /// <returns>
    /// Null when the last undone change was made again, otherwise why it could not be. If redoing
    /// throws, the change goes back on the redo stack before the exception is passed on.
    /// </returns>
    public async Task<string?> RedoAsync()
    {
        if (!_redo.TryPop(out var change))
        {
            return null;
        }

        string? error;
        try
        {
            error = await change.RedoAsync(inventory);
        }
        catch
        {
            _redo.Push(change);
            throw;
        }

        if (error is null)
        {
            _undo.AddLast(change);
        }

        return error;
    }
}
