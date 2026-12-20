using FlaUI.Core.AutomationElements;
using FlaUI.Core.WindowsAPI;
using Stockroom.Core.Persistence;

namespace Stockroom.UiTests;

/// <summary>Editing, deleting, undo and redo through the real Items page and editor.</summary>
public class ItemChangeUiTests
{
    private static readonly Core.Models.InventoryItem[] KnownItems = StockroomUiTests.KnownItems;

    [Fact]
    public async Task Editing_an_item_saves_the_new_details()
    {
        using var session = await AppSession.StartAsync(KnownItems);
        var grid = session.OpenItems(3);

        SelectAndEdit(session, grid, "BOLT-M6");
        Assert.Equal("BOLT-M6", session.Find("SkuBox").AsTextBox().Text);
        session.Find("NameBox").AsTextBox().Text = "M6 x 30 hex bolt";
        session.Find("ReorderLevelBox").AsTextBox().Text = "40";
        Save(session);

        grid = session.Find("ItemsGrid").AsGrid();
        AppSession.WaitUntil(() => AppSession.RowFor(grid, "BOLT-M6") is { } row && row.Cells.Any(c => c.Value == "M6 x 30 hex bolt"), "the grid shows the new name");
        var stored = Assert.Single(await new JsonInventoryRepository(session.DataFile).GetItemsAsync(), i => i.Sku == "BOLT-M6");
        Assert.Equal("M6 x 30 hex bolt", stored.Name);
        Assert.Equal(40, stored.ReorderLevel);
        Assert.Equal(100, stored.QuantityOnHand);
    }

    [Fact]
    public async Task Double_clicking_a_row_opens_that_item_in_the_editor()
    {
        using var session = await AppSession.StartAsync(KnownItems);
        var grid = session.OpenItems(3);

        var row = AppSession.RowFor(grid, "GLUE-PVA") ?? throw new InvalidOperationException("No GLUE-PVA row.");
        session.Window.SetForeground();
        row.Cells[1].DoubleClick();

        AppSession.WaitUntil(() => session.Find("PageTitle").Name == "Edit item", "the editor opens");
        Assert.Equal("GLUE-PVA", session.Find("SkuBox").AsTextBox().Text);
        Assert.Equal("Wood glue", session.Find("NameBox").AsTextBox().Text);
    }

    [Fact]
    public async Task Deleting_an_item_asks_first_and_No_keeps_it()
    {
        using var session = await AppSession.StartAsync(KnownItems);
        var grid = session.OpenItems(3);

        SelectRow(session, grid, "TAPE-BLU");
        session.Find("DeleteItem").AsButton().Invoke();
        var confirm = session.FindDialog("Delete item");
        Assert.Contains("Delete Painter's tape (TAPE-BLU)", AppSession.TextOf(confirm));
        session.Press(confirm, "No");

        Assert.Equal(3, grid.RowCount);
        Assert.Equal(3, (await new JsonInventoryRepository(session.DataFile).GetItemsAsync()).Count);

        session.Find("DeleteItem").AsButton().Invoke();
        session.Press(session.FindDialog("Delete item"), "Yes");

        AppSession.WaitUntil(() => grid.RowCount == 2, "the grid shows 2 rows");
        Assert.Null(AppSession.RowFor(grid, "TAPE-BLU"));
        Assert.DoesNotContain(await new JsonInventoryRepository(session.DataFile).GetItemsAsync(), i => i.Sku == "TAPE-BLU");
    }

    [Fact]
    public async Task Undo_button_brings_back_a_deleted_item_and_Ctrl_Y_deletes_it_again()
    {
        using var session = await AppSession.StartAsync(KnownItems);
        var grid = session.OpenItems(3);
        var undo = session.Find("UndoChange").AsButton();
        Assert.False(undo.IsEnabled);

        SelectRow(session, grid, "GLUE-PVA");
        session.Find("DeleteItem").AsButton().Invoke();
        session.Press(session.FindDialog("Delete item"), "Yes");
        AppSession.WaitUntil(() => grid.RowCount == 2, "the grid shows 2 rows");

        AppSession.WaitUntil(() => undo.IsEnabled, "Undo is enabled");
        undo.Invoke();

        AppSession.WaitUntil(() => grid.RowCount == 3, "the deleted item is back");
        var restored = Assert.Single(await new JsonInventoryRepository(session.DataFile).GetItemsAsync(), i => i.Sku == "GLUE-PVA");
        Assert.Equal(9, restored.QuantityOnHand);

        var redo = session.Find("RedoChange").AsButton();
        AppSession.WaitUntil(() => redo.IsEnabled, "Redo is enabled");
        session.PressKeys(grid, VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_Y);

        AppSession.WaitUntil(() => grid.RowCount == 2, "the item is deleted again");
        Assert.DoesNotContain(await new JsonInventoryRepository(session.DataFile).GetItemsAsync(), i => i.Sku == "GLUE-PVA");
    }

    [Fact]
    public async Task Ctrl_Z_on_the_Items_page_undoes_an_edit_and_the_Redo_button_makes_it_again()
    {
        using var session = await AppSession.StartAsync(KnownItems);
        var grid = session.OpenItems(3);

        SelectAndEdit(session, grid, "TAPE-BLU");
        session.Find("NameBox").AsTextBox().Text = "Blue masking tape";
        Save(session);
        grid = session.Find("ItemsGrid").AsGrid();
        AppSession.WaitUntil(() => HasName(grid, "TAPE-BLU", "Blue masking tape"), "the grid shows the new name");

        AppSession.WaitUntil(() => session.Find("UndoChange").IsEnabled, "Undo is enabled");
        session.PressKeys(grid, VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_Z);

        AppSession.WaitUntil(() => HasName(grid, "TAPE-BLU", "Painter's tape"), "the old name is back");
        Assert.Equal("Painter's tape", (await StoredAsync(session, "TAPE-BLU")).Name);

        var redo = session.Find("RedoChange").AsButton();
        AppSession.WaitUntil(() => redo.IsEnabled, "Redo is enabled");
        redo.Invoke();

        AppSession.WaitUntil(() => HasName(grid, "TAPE-BLU", "Blue masking tape"), "the edit is made again");
        Assert.Equal("Blue masking tape", (await StoredAsync(session, "TAPE-BLU")).Name);
    }

    internal static void SelectRow(AppSession session, Grid grid, string sku)
    {
        var row = AppSession.RowFor(grid, sku) ?? throw new InvalidOperationException($"No {sku} row.");
        row.Patterns.SelectionItem.Pattern.Select();
        AppSession.WaitUntil(() => session.Find("EditItem").IsEnabled, $"{sku} is selected");
    }

    internal static void SelectAndEdit(AppSession session, Grid grid, string sku)
    {
        SelectRow(session, grid, sku);
        session.Find("EditItem").AsButton().Invoke();
        AppSession.WaitUntil(() => session.Find("PageTitle").Name == "Edit item", "the editor opens");
        AppSession.WaitUntil(() => session.Find("SkuBox").AsTextBox().Text == sku, $"the editor shows {sku}");
    }

    private static void Save(AppSession session)
    {
        var save = session.Find("SaveItem").AsButton();
        AppSession.WaitUntil(() => save.IsEnabled, "Save is enabled");
        save.Invoke();
        AppSession.WaitUntil(() => session.Find("PageTitle").Name == "Items", "the list is back");
    }

    private static bool HasName(Grid grid, string sku, string name) =>
        AppSession.RowFor(grid, sku) is { } row && row.Cells.Any(c => c.Value == name);

    private static async Task<Core.Models.InventoryItem> StoredAsync(AppSession session, string sku) =>
        Assert.Single(await new JsonInventoryRepository(session.DataFile).GetItemsAsync(), i => i.Sku == sku);
}
