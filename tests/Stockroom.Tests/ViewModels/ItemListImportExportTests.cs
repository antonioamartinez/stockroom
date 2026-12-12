using Stockroom.Presentation.ViewModels;
using Stockroom.Tests.TestDoubles;

namespace Stockroom.Tests.ViewModels;

public sealed class ItemListImportExportTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "stockroom-tests", Guid.NewGuid().ToString("N"));

    public ItemListImportExportTests() => Directory.CreateDirectory(_directory);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static TestApp CreateApp() => new(
        TestData.Item(sku: "BOLT-M6", name: "M6 hex bolt", category: "Fasteners", quantity: 100, reorderLevel: 20, unitCost: 0.18m),
        TestData.Item(sku: "TAPE-BLU", name: "Painter's tape", category: "Consumables", quantity: 2, reorderLevel: 5, unitCost: 4.25m));

    private string WriteFile(string name, string text)
    {
        var path = Path.Combine(_directory, name);
        File.WriteAllText(path, text);
        return path;
    }

    [Theory]
    [InlineData("items.csv")]
    [InlineData("items.json")]
    public async Task Export_then_import_into_an_empty_stockroom_recreates_every_item(string fileName)
    {
        using var source = CreateApp();
        var sourceList = await source.NavigateToAsync<ItemListViewModel>();
        sourceList.SearchText = "bolt";
        source.Dialogs.FileToSave = Path.Combine(_directory, fileName);

        await sourceList.ExportCommand.ExecuteAsync();

        Assert.Contains("Wrote 2 items", Assert.Single(source.Dialogs.Messages));

        using var target = new TestApp();
        var targetList = await target.NavigateToAsync<ItemListViewModel>();
        target.Dialogs.FileToOpen = source.Dialogs.FileToSave;

        await targetList.ImportCommand.ExecuteAsync();

        Assert.Equal("Added 2, updated 0, skipped 0.", Assert.Single(target.Dialogs.Messages));
        Assert.Empty(target.Dialogs.Confirmations);
        Assert.Equal(
            (await source.Inventory.GetItemsAsync()).Select(i => (i.Sku, i.Name, i.Category, i.QuantityOnHand, i.ReorderLevel, i.UnitCost)),
            targetList.Items.Select(i => (i.Sku, i.Name, i.Category, i.QuantityOnHand, i.ReorderLevel, i.UnitCost)));
    }

    [Fact]
    public async Task Cancelling_either_file_dialog_does_nothing()
    {
        using var app = CreateApp();
        var list = await app.NavigateToAsync<ItemListViewModel>();

        await list.ImportCommand.ExecuteAsync();
        await list.ExportCommand.ExecuteAsync();

        Assert.Empty(app.Dialogs.Messages);
        Assert.Empty(app.Dialogs.Errors);
        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task A_file_with_errors_imports_nothing_and_lists_the_problems()
    {
        using var app = CreateApp();
        var list = await app.NavigateToAsync<ItemListViewModel>();
        app.Dialogs.FileToOpen = WriteFile("bad.csv", "Sku,Name\nNUT-M6,M6 nut\n,No SKU\n");

        await list.ImportCommand.ExecuteAsync();

        Assert.Contains("Line 3: SKU is required.", Assert.Single(app.Dialogs.Errors));
        Assert.Equal(2, list.Items.Count);
    }

    [Fact]
    public async Task Existing_skus_are_updated_when_the_user_says_yes()
    {
        using var app = CreateApp();
        var list = await app.NavigateToAsync<ItemListViewModel>();
        app.Dialogs.ConfirmResult = true;
        app.Dialogs.FileToOpen = WriteFile("items.csv", "Sku,Name,QuantityOnHand\nbolt-m6,M6 x 30 bolt,999\nNUT-M6,M6 nut,25\n");

        await list.ImportCommand.ExecuteAsync();

        Assert.Contains("1 of the 2 items in the file use SKUs that are already in the stockroom: bolt-m6.", Assert.Single(app.Dialogs.Confirmations));
        Assert.Equal("Added 1, updated 1, skipped 0.", Assert.Single(app.Dialogs.Messages));
        var bolt = list.Items.Single(i => i.Sku == "BOLT-M6");
        Assert.Equal("M6 x 30 bolt", bolt.Name);
        Assert.Equal(100, bolt.QuantityOnHand);
        Assert.Equal(25, list.Items.Single(i => i.Sku == "NUT-M6").QuantityOnHand);
    }

    [Fact]
    public async Task Existing_skus_are_skipped_when_the_user_says_no()
    {
        using var app = CreateApp();
        var list = await app.NavigateToAsync<ItemListViewModel>();
        app.Dialogs.ConfirmResult = false;
        app.Dialogs.FileToOpen = WriteFile("items.json", """[{ "sku": "TAPE-BLU", "name": "Renamed" }, { "sku": "NUT-M6", "name": "M6 nut" }]""");

        await list.ImportCommand.ExecuteAsync();

        Assert.Equal("Added 1, updated 0, skipped 1.", Assert.Single(app.Dialogs.Messages));
        Assert.Equal("Painter's tape", list.Items.Single(i => i.Sku == "TAPE-BLU").Name);
        Assert.Equal(3, list.Items.Count);
    }

    [Fact]
    public async Task A_disk_error_during_import_shows_the_error_and_the_list_shows_what_is_stored()
    {
        var bolt = TestData.Item(sku: "BOLT-M6", name: "M6 hex bolt", quantity: 100);
        var tape = TestData.Item(sku: "TAPE-BLU", name: "Painter's tape", quantity: 2);
        using var app = new TestApp(new DiskFullRepository(2, bolt, tape));
        var list = await app.NavigateToAsync<ItemListViewModel>();
        await app.Inventory.DeleteItemAsync(tape.Id);
        app.Dialogs.FileToOpen = WriteFile("items.csv", "Sku,Name\nNUT-M6,M6 nut\nWASH-M6,M6 washer\n");

        await list.ImportCommand.ExecuteAsync();

        Assert.Contains("not enough space", Assert.Single(app.Dialogs.Errors));
        Assert.Equal(["BOLT-M6"], list.Items.Select(i => i.Sku));
    }

    [Fact]
    public async Task Export_refuses_a_file_type_it_cannot_write()
    {
        using var app = CreateApp();
        var list = await app.NavigateToAsync<ItemListViewModel>();
        app.Dialogs.FileToSave = Path.Combine(_directory, "items.xlsx");

        await list.ExportCommand.ExecuteAsync();

        Assert.Single(app.Dialogs.Errors);
        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task A_long_list_of_problems_is_cut_short()
    {
        using var app = CreateApp();
        var list = await app.NavigateToAsync<ItemListViewModel>();
        var rows = string.Concat(Enumerable.Range(1, 25).Select(i => $",Item {i}\n"));
        app.Dialogs.FileToOpen = WriteFile("bad.csv", "Sku,Name\n" + rows);

        await list.ImportCommand.ExecuteAsync();

        var error = Assert.Single(app.Dialogs.Errors);
        Assert.Contains("Line 11: SKU is required.", error);
        Assert.DoesNotContain("Line 12:", error);
        Assert.EndsWith("and 15 more", error);
    }

    [Fact]
    public async Task Undo_and_redo_work_on_imported_items_and_on_changes_made_before_the_import()
    {
        using var app = CreateApp();
        var list = await app.NavigateToAsync<ItemListViewModel>();
        list.SelectedItem = list.Items.Single(i => i.Sku == "TAPE-BLU");
        await list.DeleteCommand.ExecuteAsync();
        app.Dialogs.FileToOpen = WriteFile("items.csv", "Sku,Name,QuantityOnHand\nNUT-M6,M6 nut,25\n");
        await list.ImportCommand.ExecuteAsync();
        var nut = list.Items.Single(i => i.Sku == "NUT-M6");
        var nutHistory = await app.Inventory.GetMovementsAsync(nut.Id);
        list.SelectedItem = nut;
        await list.DeleteCommand.ExecuteAsync();

        await list.UndoCommand.ExecuteAsync();
        var restored = list.Items.Single(i => i.Sku == "NUT-M6");
        Assert.Equal((nut.Id, 25), (restored.Id, restored.QuantityOnHand));
        Assert.Equal(nutHistory, await app.Inventory.GetMovementsAsync(nut.Id));

        await list.UndoCommand.ExecuteAsync();
        Assert.Equal(["BOLT-M6", "NUT-M6", "TAPE-BLU"], list.Items.Select(i => i.Sku).Order());
        Assert.False(list.UndoCommand.CanExecute(null));

        await list.RedoCommand.ExecuteAsync();
        await list.RedoCommand.ExecuteAsync();
        Assert.Equal(["BOLT-M6"], list.Items.Select(i => i.Sku));
        Assert.Empty(app.Dialogs.Errors);
    }
}
