using Stockroom.Core.Persistence;
using Stockroom.Core.Services;
using Stockroom.Core.Transfer;
using Stockroom.Tests.TestDoubles;

namespace Stockroom.Tests.Transfer;

public class ImportTests
{
    private readonly FixedTimeProvider _clock = new();

    [Fact]
    public async Task New_records_become_items_with_an_opening_balance()
    {
        var service = new InventoryService(new InMemoryInventoryRepository(), _clock);

        var summary = await service.ImportAsync([new ItemRecord("NUT-M6", "M6 nut", "Fasteners", 25, 10, 0.09m)], ExistingSkuHandling.Skip);

        Assert.Equal((1, 0, 0), (summary.Added, summary.Updated, summary.Skipped));
        Assert.Empty(summary.Failed);
        var item = Assert.Single(await service.GetItemsAsync());
        Assert.Equal(("NUT-M6", 25, 10, 0.09m), (item.Sku, item.QuantityOnHand, item.ReorderLevel, item.UnitCost));
        Assert.Equal(InventoryService.OpeningBalanceReason, Assert.Single(await service.GetMovementsAsync(item.Id)).Reason);
    }

    [Fact]
    public async Task A_disk_error_while_importing_saves_none_of_the_rows()
    {
        var existing = TestData.Item(sku: "BOLT-M6", name: "M6 hex bolt", quantity: 40);
        var service = new InventoryService(new DiskFullRepository(2, existing), _clock);
        ItemRecord[] records =
        [
            new("NUT-M6", "M6 nut", "Fasteners", 25, 10, 0.09m),
            new("WASH-M6", "M6 washer", "Fasteners", 50, 10, 0.02m),
        ];

        await Assert.ThrowsAsync<IOException>(() => service.ImportAsync(records, ExistingSkuHandling.Skip));

        Assert.Equal(existing, Assert.Single(await service.GetItemsAsync()));
    }

    [Fact]
    public async Task Existing_skus_are_left_alone_when_skipping()
    {
        var existing = TestData.Item(sku: "BOLT-M6", name: "M6 hex bolt", quantity: 40);
        var service = new InventoryService(new InMemoryInventoryRepository([existing]), _clock);

        var summary = await service.ImportAsync([new ItemRecord("bolt-m6", "Renamed", "", 999, 1, 1m)], ExistingSkuHandling.Skip);

        Assert.Equal((0, 0, 1), (summary.Added, summary.Updated, summary.Skipped));
        Assert.Equal(existing, Assert.Single(await service.GetItemsAsync()));
    }

    [Fact]
    public async Task Updating_existing_skus_changes_details_but_never_quantity()
    {
        var existing = TestData.Item(sku: "BOLT-M6", name: "M6 hex bolt", quantity: 40);
        var service = new InventoryService(new InMemoryInventoryRepository([existing]), _clock);

        var summary = await service.ImportAsync([new ItemRecord("BOLT-M6", "M6 x 30 bolt", "Bolts", 999, 12, 0.3m)], ExistingSkuHandling.UpdateDetails);

        Assert.Equal((0, 1, 0), (summary.Added, summary.Updated, summary.Skipped));
        var stored = Assert.Single(await service.GetItemsAsync());
        Assert.Equal(existing with { Name = "M6 x 30 bolt", Category = "Bolts", ReorderLevel = 12, UnitCost = 0.3m }, stored);
        Assert.Empty(await service.GetMovementsAsync(existing.Id));
    }
}
