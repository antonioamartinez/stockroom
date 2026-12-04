using Stockroom.Core.Models;
using Stockroom.Core.Persistence;

namespace Stockroom.Tests.TestDoubles;

/// <summary>
/// Holds each plain read until <paramref name="concurrentReads"/> callers are reading at once, the
/// way a slow disk or a busy UI thread can line two operations up. Code that reads, checks, then
/// writes in separate calls will act on the same stale values; <see cref="UpdateAsync{T}"/> is
/// passed straight through because it is meant to be the safe path.
/// </summary>
public sealed class SlowReadRepository(IInventoryRepository inner, int concurrentReads) : IInventoryRepository
{
    private readonly TaskCompletionSource _allReading = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _reads;

    public async Task<IReadOnlyList<InventoryItem>> GetItemsAsync(CancellationToken cancellationToken = default)
    {
        await LineUpAsync();
        return await inner.GetItemsAsync(cancellationToken);
    }

    public async Task<InventoryItem?> GetItemAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await LineUpAsync();
        return await inner.GetItemAsync(id, cancellationToken);
    }

    public Task UpsertItemAsync(InventoryItem item, CancellationToken cancellationToken = default) =>
        inner.UpsertItemAsync(item, cancellationToken);

    public Task<bool> DeleteItemAsync(Guid id, CancellationToken cancellationToken = default) =>
        inner.DeleteItemAsync(id, cancellationToken);

    public Task<IReadOnlyList<StockMovement>> GetMovementsAsync(Guid itemId, CancellationToken cancellationToken = default) =>
        inner.GetMovementsAsync(itemId, cancellationToken);

    public Task ApplyMovementAsync(InventoryItem updatedItem, StockMovement movement, CancellationToken cancellationToken = default) =>
        inner.ApplyMovementAsync(updatedItem, movement, cancellationToken);

    public Task<T> UpdateAsync<T>(Func<IReadOnlyList<InventoryItem>, ItemChange<T>> decide, CancellationToken cancellationToken = default) =>
        inner.UpdateAsync(decide, cancellationToken);

    private async Task LineUpAsync()
    {
        if (Interlocked.Increment(ref _reads) >= concurrentReads)
        {
            _allReading.TrySetResult();
        }

        // A timeout rather than a hang if the code under test never overlaps its reads.
        await Task.WhenAny(_allReading.Task, Task.Delay(TimeSpan.FromSeconds(2)));
    }
}
