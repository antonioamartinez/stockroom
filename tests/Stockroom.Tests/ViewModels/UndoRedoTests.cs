using Microsoft.Extensions.DependencyInjection;
using Stockroom.Core.Services;
using Stockroom.Presentation.Undo;
using Stockroom.Presentation.ViewModels;
using Stockroom.Tests.TestDoubles;

namespace Stockroom.Tests.ViewModels;

public class UndoRedoTests
{
    private static TestApp CreateApp() => new(
        TestData.Item(sku: "BOLT-M6", name: "M6 hex bolt", quantity: 100),
        TestData.Item(sku: "TAPE-BLU", name: "Painter's tape", quantity: 2));

    [Fact]
    public async Task Nothing_to_undo_or_redo_when_the_app_starts()
    {
        using var app = CreateApp();
        var list = await app.NavigateToAsync<ItemListViewModel>();

        Assert.False(list.UndoCommand.CanExecute(null));
        Assert.False(list.RedoCommand.CanExecute(null));
        Assert.Equal("Nothing to undo", list.UndoToolTip);
        Assert.Equal("Nothing to redo", list.RedoToolTip);
    }

    [Fact]
    public async Task Undoing_a_delete_brings_back_the_item_and_its_stock_history()
    {
        using var app = CreateApp();
        var bolt = (await app.Inventory.GetItemsAsync()).Single(i => i.Sku == "BOLT-M6");
        await app.Inventory.AdjustStockAsync(bolt.Id, -30, "Job 12");
        var historyBefore = await app.Inventory.GetMovementsAsync(bolt.Id);
        var list = await app.NavigateToAsync<ItemListViewModel>();
        list.SelectedItem = list.Items.Single(i => i.Sku == "BOLT-M6");

        await list.DeleteCommand.ExecuteAsync();
        Assert.DoesNotContain(list.Items, i => i.Sku == "BOLT-M6");
        Assert.Equal("Undo delete M6 hex bolt (Ctrl+Z)", list.UndoToolTip);

        await list.UndoCommand.ExecuteAsync();

        var restored = list.Items.Single(i => i.Sku == "BOLT-M6");
        Assert.Equal(bolt.Id, restored.Id);
        Assert.Equal(70, restored.QuantityOnHand);
        Assert.Equal(historyBefore, await app.Inventory.GetMovementsAsync(bolt.Id));
        Assert.False(list.UndoCommand.CanExecute(null));
        Assert.True(list.RedoCommand.CanExecute(null));
    }

    [Fact]
    public async Task Redoing_a_delete_deletes_the_item_again()
    {
        using var app = CreateApp();
        var list = await app.NavigateToAsync<ItemListViewModel>();
        list.SelectedItem = list.Items.Single(i => i.Sku == "TAPE-BLU");
        await list.DeleteCommand.ExecuteAsync();
        await list.UndoCommand.ExecuteAsync();

        await list.RedoCommand.ExecuteAsync();

        Assert.DoesNotContain(list.Items, i => i.Sku == "TAPE-BLU");
        Assert.Single(await app.Inventory.GetItemsAsync());
        Assert.True(list.UndoCommand.CanExecute(null));
        Assert.False(list.RedoCommand.CanExecute(null));
    }

    [Fact]
    public async Task Undoing_an_add_from_the_editor_removes_the_new_item_and_redo_restores_it()
    {
        using var app = CreateApp();
        var editor = await app.NavigateToAsync<ItemEditorViewModel>();
        editor.Sku = "NUT-M6";
        editor.Name = "M6 nut";
        editor.UnitCost = "0.1";
        editor.OpeningQuantity = "25";
        await editor.SaveCommand.ExecuteAsync();
        var list = Assert.IsType<ItemListViewModel>(app.Navigation.Current);
        var added = list.Items.Single(i => i.Sku == "NUT-M6");
        Assert.Equal("Undo add M6 nut (Ctrl+Z)", list.UndoToolTip);

        await list.UndoCommand.ExecuteAsync();
        Assert.DoesNotContain(list.Items, i => i.Sku == "NUT-M6");
        Assert.Empty(await app.Inventory.GetMovementsAsync(added.Id));

        await list.RedoCommand.ExecuteAsync();
        Assert.Equal(added, list.Items.Single(i => i.Sku == "NUT-M6"));
        Assert.Equal(25, Assert.Single(await app.Inventory.GetMovementsAsync(added.Id)).Quantity);
    }

    [Fact]
    public async Task Undoing_an_edit_restores_the_old_details_and_keeps_stock_moved_since()
    {
        using var app = CreateApp();
        var bolt = (await app.Inventory.GetItemsAsync()).Single(i => i.Sku == "BOLT-M6");
        var editor = await app.NavigateToAsync<ItemEditorViewModel>(bolt.Id);
        editor.Name = "M6 x 30 bolt";
        editor.ReorderLevel = "40";
        await editor.SaveCommand.ExecuteAsync();
        await app.Inventory.AdjustStockAsync(bolt.Id, 5, "Delivery");
        var list = await app.NavigateToAsync<ItemListViewModel>();
        Assert.Equal("Undo rename M6 hex bolt to M6 x 30 bolt (Ctrl+Z)", list.UndoToolTip);

        await list.UndoCommand.ExecuteAsync();

        var undone = list.Items.Single(i => i.Id == bolt.Id);
        Assert.Equal("M6 hex bolt", undone.Name);
        Assert.Equal(bolt.ReorderLevel, undone.ReorderLevel);
        Assert.Equal(105, undone.QuantityOnHand);

        await list.RedoCommand.ExecuteAsync();

        var redone = list.Items.Single(i => i.Id == bolt.Id);
        Assert.Equal("M6 x 30 bolt", redone.Name);
        Assert.Equal(40, redone.ReorderLevel);
        Assert.Equal(105, redone.QuantityOnHand);
    }

    [Fact]
    public async Task Saving_an_item_without_changing_its_details_records_nothing()
    {
        using var app = CreateApp();
        var bolt = (await app.Inventory.GetItemsAsync()).Single(i => i.Sku == "BOLT-M6");
        var editor = await app.NavigateToAsync<ItemEditorViewModel>(bolt.Id);
        editor.Name = bolt.Name + " ";
        await editor.SaveCommand.ExecuteAsync();

        var list = Assert.IsType<ItemListViewModel>(app.Navigation.Current);

        Assert.False(list.UndoCommand.CanExecute(null));
    }

    [Fact]
    public async Task Undo_goes_back_through_several_changes_in_order()
    {
        using var app = CreateApp();
        var list = await app.NavigateToAsync<ItemListViewModel>();
        list.SelectedItem = list.Items.Single(i => i.Sku == "BOLT-M6");
        await list.DeleteCommand.ExecuteAsync();
        list.SelectedItem = list.Items.Single(i => i.Sku == "TAPE-BLU");
        await list.DeleteCommand.ExecuteAsync();
        Assert.Empty(list.Items);

        await list.UndoCommand.ExecuteAsync();
        Assert.Equal(["TAPE-BLU"], list.Items.Select(i => i.Sku));

        await list.UndoCommand.ExecuteAsync();
        Assert.Equal(2, list.Items.Count);
        Assert.Equal("Redo delete M6 hex bolt (Ctrl+Y)", list.RedoToolTip);
    }

    [Fact]
    public async Task A_new_change_after_an_undo_clears_redo()
    {
        using var app = CreateApp();
        var list = await app.NavigateToAsync<ItemListViewModel>();
        list.SelectedItem = list.Items.Single(i => i.Sku == "BOLT-M6");
        await list.DeleteCommand.ExecuteAsync();
        await list.UndoCommand.ExecuteAsync();
        Assert.True(list.RedoCommand.CanExecute(null));

        list.SelectedItem = list.Items.Single(i => i.Sku == "TAPE-BLU");
        await list.DeleteCommand.ExecuteAsync();

        Assert.False(list.RedoCommand.CanExecute(null));
    }

    [Fact]
    public async Task Undo_that_can_no_longer_work_shows_why_and_leaves_the_history()
    {
        using var app = CreateApp();
        var list = await app.NavigateToAsync<ItemListViewModel>();
        list.SelectedItem = list.Items.Single(i => i.Sku == "TAPE-BLU");
        await list.DeleteCommand.ExecuteAsync();
        await app.Inventory.SaveItemAsync(TestData.Item(sku: "TAPE-BLU", name: "Blue tape, new supplier"));

        await list.UndoCommand.ExecuteAsync();

        Assert.Contains("SKU TAPE-BLU is now used by another item.", Assert.Single(app.Dialogs.Errors));
        Assert.Equal("Blue tape, new supplier", list.Items.Single(i => i.Sku == "TAPE-BLU").Name);
        Assert.False(list.UndoCommand.CanExecute(null));
        Assert.False(list.RedoCommand.CanExecute(null));
    }

    [Fact]
    public async Task The_history_is_kept_when_leaving_the_items_page_and_coming_back()
    {
        using var app = CreateApp();
        var list = await app.NavigateToAsync<ItemListViewModel>();
        list.SelectedItem = list.Items.Single(i => i.Sku == "BOLT-M6");
        await list.DeleteCommand.ExecuteAsync();

        await app.NavigateToAsync<DashboardViewModel>();
        var again = await app.NavigateToAsync<ItemListViewModel>();

        Assert.NotSame(list, again);
        Assert.True(again.UndoCommand.CanExecute(null));
        await again.UndoCommand.ExecuteAsync();
        Assert.Contains(again.Items, i => i.Sku == "BOLT-M6");
    }

    [Fact]
    public async Task The_history_keeps_only_the_most_recent_changes()
    {
        using var app = CreateApp();
        var history = app.Services.GetRequiredService<UndoHistory>();
        var undone = new List<string>();
        for (var i = 0; i <= UndoHistory.Capacity; i++)
        {
            history.Record(new RecordingChange($"change {i}", undone));
        }

        while (history.CanUndo)
        {
            Assert.Null(await history.UndoAsync());
        }

        Assert.Equal(UndoHistory.Capacity, undone.Count);
        Assert.Equal($"change {UndoHistory.Capacity}", undone[0]);
        Assert.Equal("change 1", undone[^1]);
        Assert.Equal("change 1", history.NextRedo);
    }

    private sealed class RecordingChange(string description, List<string> undone) : IUndoableChange
    {
        public string Description => description;

        public Task<string?> UndoAsync(InventoryService inventory)
        {
            undone.Add(description);
            return Task.FromResult<string?>(null);
        }

        public Task<string?> RedoAsync(InventoryService inventory) => Task.FromResult<string?>(null);
    }
}
