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
        Assert.Empty(app.Dialogs.Confirmations);
        Assert.DoesNotContain(list.Items, i => i.Sku == "NUT-M6");
        Assert.Empty(await app.Inventory.GetMovementsAsync(added.Id));

        await list.RedoCommand.ExecuteAsync();
        Assert.Equal(added, list.Items.Single(i => i.Sku == "NUT-M6"));
        Assert.Equal(25, Assert.Single(await app.Inventory.GetMovementsAsync(added.Id)).Quantity);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Undoing_an_add_asks_first_when_stock_has_moved_since(bool confirm)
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
        await app.Inventory.AdjustStockAsync(added.Id, -5, "Job 12");
        app.Dialogs.ConfirmResult = confirm;

        await list.UndoCommand.ExecuteAsync();

        Assert.Contains("M6 nut has stock movements since it was added.", Assert.Single(app.Dialogs.Confirmations));
        Assert.Equal(confirm, !list.Items.Any(i => i.Sku == "NUT-M6"));
        Assert.Equal(confirm ? 0 : 2, (await app.Inventory.GetMovementsAsync(added.Id)).Count);
        Assert.Equal(!confirm, list.UndoCommand.CanExecute(null));
        Assert.Equal(confirm, list.RedoCommand.CanExecute(null));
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
        await app.Inventory.SaveItemAsync(TestData.Item(sku: "TAPE-BLU", name: "Blue tape, new supplier"), isNew: true);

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

    [Fact]
    public async Task A_change_whose_undo_throws_stays_on_the_undo_history()
    {
        using var app = CreateApp();
        var history = app.Services.GetRequiredService<UndoHistory>();
        history.Record(new FailingChange(failUndo: true, failRedo: false));

        await Assert.ThrowsAsync<IOException>(history.UndoAsync);

        Assert.True(history.CanUndo);
        Assert.Equal("failing change", history.NextUndo);
        Assert.False(history.CanRedo);
    }

    [Fact]
    public async Task A_change_whose_redo_throws_stays_on_the_redo_history()
    {
        using var app = CreateApp();
        var history = app.Services.GetRequiredService<UndoHistory>();
        history.Record(new FailingChange(failUndo: false, failRedo: true));
        Assert.Null(await history.UndoAsync());

        await Assert.ThrowsAsync<IOException>(history.RedoAsync);

        Assert.True(history.CanRedo);
        Assert.Equal("failing change", history.NextRedo);
        Assert.False(history.CanUndo);
    }

    [Fact]
    public async Task Redo_waits_while_an_undo_is_running_so_the_stacks_keep_their_order()
    {
        using var app = CreateApp();
        var history = app.Services.GetRequiredService<UndoHistory>();
        var first = new GatedChange("first");
        history.Record(first);
        history.Record(new GatedChange("second"));
        Assert.Null(await history.UndoAsync());
        var list = await app.NavigateToAsync<ItemListViewModel>();
        var redoChanges = 0;
        list.RedoCommand.CanExecuteChanged += (_, _) => redoChanges++;
        first.Gate = new TaskCompletionSource<string?>();

        var undo = list.UndoCommand.ExecuteAsync();

        Assert.True(list.UndoCommand.IsRunning);
        Assert.False(list.RedoCommand.CanExecute(null));
        await list.RedoCommand.ExecuteAsync();
        Assert.Equal("second", history.NextRedo);

        first.Gate.SetResult(null);
        await undo;

        Assert.True(redoChanges >= 2);
        Assert.True(list.RedoCommand.CanExecute(null));
        Assert.False(history.CanUndo);
        Assert.Equal("first", history.NextRedo);
    }

    [Fact]
    public async Task Undo_waits_while_a_redo_is_running()
    {
        using var app = CreateApp();
        var history = app.Services.GetRequiredService<UndoHistory>();
        history.Record(new GatedChange("first"));
        var second = new GatedChange("second");
        history.Record(second);
        Assert.Null(await history.UndoAsync());
        var list = await app.NavigateToAsync<ItemListViewModel>();
        second.Gate = new TaskCompletionSource<string?>();

        var redo = list.RedoCommand.ExecuteAsync();

        Assert.True(list.RedoCommand.IsRunning);
        Assert.False(list.UndoCommand.CanExecute(null));
        await list.UndoCommand.ExecuteAsync();
        Assert.Equal("first", history.NextUndo);

        second.Gate.SetResult(null);
        await redo;

        Assert.True(list.UndoCommand.CanExecute(null));
        Assert.Equal("second", history.NextUndo);
        Assert.False(history.CanRedo);
    }

    private sealed class GatedChange(string description) : IUndoableChange
    {
        /// <summary>When set, Undo and Redo wait for it, so a test can act while the step runs.</summary>
        public TaskCompletionSource<string?>? Gate { get; set; }

        public string Description => description;

        public Task<string?> UndoAsync(InventoryService inventory) => Gate?.Task ?? Task.FromResult<string?>(null);

        public Task<string?> RedoAsync(InventoryService inventory) => Gate?.Task ?? Task.FromResult<string?>(null);
    }

    private sealed class FailingChange(bool failUndo, bool failRedo) : IUndoableChange
    {
        public string Description => "failing change";

        public Task<string?> UndoAsync(InventoryService inventory) =>
            failUndo ? Task.FromException<string?>(new IOException("Disk full")) : Task.FromResult<string?>(null);

        public Task<string?> RedoAsync(InventoryService inventory) =>
            failRedo ? Task.FromException<string?>(new IOException("Disk full")) : Task.FromResult<string?>(null);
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
