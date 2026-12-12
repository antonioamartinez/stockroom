using Stockroom.Core.Models;
using Stockroom.Core.Persistence;

namespace Stockroom.Tests.TestDoubles;

/// <summary>
/// A store whose disk fills up: a write that would hold more than <paramref name="maxItems"/> items
/// throws, and nothing from it is kept. Reads see only what was written, like a file store.
/// </summary>
public sealed class DiskFullRepository(int maxItems, params InventoryItem[] seed) : DocumentInventoryRepository
{
    private InventoryDocument _stored = new() { Items = [.. seed] };

    protected override Task<InventoryDocument> LoadAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Copy(_stored));

    protected override Task PersistAsync(InventoryDocument document, CancellationToken cancellationToken)
    {
        if (document.Items.Count > maxItems)
        {
            throw new IOException("There is not enough space on the disk.");
        }

        _stored = Copy(document);
        return Task.CompletedTask;
    }

    private static InventoryDocument Copy(InventoryDocument document) =>
        new() { Items = [.. document.Items], Movements = [.. document.Movements] };
}
