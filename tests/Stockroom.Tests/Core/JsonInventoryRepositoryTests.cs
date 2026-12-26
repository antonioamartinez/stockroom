using Stockroom.Core.Models;
using Stockroom.Core.Persistence;
using Stockroom.Core.Services;
using Stockroom.Tests.TestDoubles;

namespace Stockroom.Tests.Core;

public sealed class JsonInventoryRepositoryTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "stockroom-tests", Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_directory, "inventory.json");

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task Returns_an_empty_inventory_when_the_file_does_not_exist()
    {
        var repository = new JsonInventoryRepository(FilePath);

        Assert.Empty(await repository.GetItemsAsync());
    }

    [Fact]
    public async Task Items_and_movements_survive_a_round_trip_through_the_file()
    {
        var item = TestData.Item(quantity: 4, unitCost: 1.75m);
        var movement = new StockMovement(item.Id, 4, "Delivery", FixedTimeProvider.DefaultNow);
        await new JsonInventoryRepository(FilePath).ApplyMovementAsync(item, movement);

        var reloaded = new JsonInventoryRepository(FilePath);

        Assert.Equal(item, Assert.Single(await reloaded.GetItemsAsync()));
        Assert.Equal(movement, Assert.Single(await reloaded.GetMovementsAsync(item.Id)));
    }

    [Fact]
    public async Task A_copy_of_the_data_file_restores_into_a_new_folder_without_its_lock_file()
    {
        var item = TestData.Item(quantity: 4);
        var movement = new StockMovement(item.Id, 4, "Delivery", FixedTimeProvider.DefaultNow);
        await new JsonInventoryRepository(FilePath).ApplyMovementAsync(item, movement);
        var restoredPath = Path.Combine(_directory, "restored", "inventory.json");
        Directory.CreateDirectory(Path.GetDirectoryName(restoredPath)!);
        File.Copy(FilePath, restoredPath);

        var restored = new JsonInventoryRepository(restoredPath);

        Assert.Equal(item, Assert.Single(await restored.GetItemsAsync()));
        Assert.Equal(movement, Assert.Single(await restored.GetMovementsAsync(item.Id)));
    }

    [Fact]
    public async Task Leaves_only_the_data_file_and_its_lock_file_behind()
    {
        var repository = new JsonInventoryRepository(FilePath);
        await repository.UpsertItemAsync(TestData.Item());

        Assert.Equal([FilePath, repository.LockFilePath], Directory.GetFiles(_directory).Order());
    }

    [Fact]
    public async Task A_second_store_on_the_same_file_sees_writes_made_after_it_first_read()
    {
        var first = new JsonInventoryRepository(FilePath);
        var second = new JsonInventoryRepository(FilePath);
        Assert.Empty(await second.GetItemsAsync());

        var item = TestData.Item();
        await first.UpsertItemAsync(item);

        Assert.Equal(item, Assert.Single(await second.GetItemsAsync()));
    }

    [Fact]
    public async Task Two_stores_on_the_same_file_keep_each_others_writes()
    {
        // Each store has its own in-process gate, so only the file lock keeps them apart.
        var first = new InventoryService(new JsonInventoryRepository(FilePath), new FixedTimeProvider());
        var second = new InventoryService(new JsonInventoryRepository(FilePath), new FixedTimeProvider());
        await first.GetItemsAsync();
        await second.GetItemsAsync();

        await Task.WhenAll(
            Task.Run(() => SaveManyAsync(first, "A")),
            Task.Run(() => SaveManyAsync(second, "B")));

        var stored = await new JsonInventoryRepository(FilePath).GetItemsAsync();
        Assert.Equal(60, stored.Count);
        Assert.Equal(30, stored.Count(i => i.Sku.StartsWith("A-", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Two_stores_on_the_same_file_cannot_both_claim_a_sku()
    {
        var stores = Enumerable.Range(0, 2)
            .Select(_ => new InventoryService(new JsonInventoryRepository(FilePath), new FixedTimeProvider()))
            .ToList();
        foreach (var store in stores)
        {
            await store.GetItemsAsync();
        }

        var results = await Task.WhenAll(stores.Select((store, n) =>
            Task.Run(() => store.SaveItemAsync(TestData.Item(sku: "BOLT-M6", name: $"Bolt from store {n}"), isNew: true))));

        Assert.Single(results, r => r.Succeeded);
        Assert.Single(await new JsonInventoryRepository(FilePath).GetItemsAsync());
    }

    [Fact]
    public async Task Saving_an_edit_does_not_bring_back_an_item_another_store_deleted()
    {
        var item = TestData.Item(quantity: 8);
        var editing = new InventoryService(new JsonInventoryRepository(FilePath), new FixedTimeProvider());
        var deleting = new InventoryService(new JsonInventoryRepository(FilePath), new FixedTimeProvider());
        await editing.SaveItemAsync(item, isNew: true);
        await editing.GetItemAsync(item.Id);

        await deleting.DeleteItemAsync(item.Id);
        var result = await editing.SaveItemAsync(item with { Name = "Renamed" }, isNew: false);

        Assert.False(result.Succeeded);
        Assert.Empty(await new JsonInventoryRepository(FilePath).GetItemsAsync());
    }

    [Fact]
    public async Task Gives_up_with_an_error_when_another_process_holds_the_lock_too_long()
    {
        var repository = new JsonInventoryRepository(FilePath, lockTimeout: TimeSpan.FromMilliseconds(200));
        await repository.GetItemsAsync();

        using (new FileStream(repository.LockFilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var error = await Assert.ThrowsAsync<IOException>(() => repository.UpsertItemAsync(TestData.Item()));
            Assert.Contains("in use by another process", error.Message);
        }

        await repository.UpsertItemAsync(TestData.Item());
        Assert.Single(await repository.GetItemsAsync());
    }

    private static async Task SaveManyAsync(InventoryService inventory, string prefix)
    {
        for (var i = 0; i < 30; i++)
        {
            var result = await inventory.SaveItemAsync(TestData.Item(sku: $"{prefix}-{i}", name: $"Item {prefix}{i}"), isNew: true);
            Assert.True(result.Succeeded, result.Error);
        }
    }
}
