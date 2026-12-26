using FlaUI.Core.AutomationElements;
using Stockroom.Core.Persistence;
using Stockroom.Core.Transfer;

namespace Stockroom.UiTests;

/// <summary>The stock panel on the editor, and import and export through the real file dialogs.</summary>
public class StockAndTransferUiTests
{
    private static readonly Core.Models.InventoryItem[] KnownItems = StockroomUiTests.KnownItems;

    [Fact]
    public async Task Receiving_and_issuing_stock_updates_the_count_and_the_history()
    {
        using var session = await AppSession.StartAsync(KnownItems);
        var grid = session.OpenItems(3);
        ItemChangeUiTests.SelectAndEdit(session, grid, "BOLT-M6");
        var onHand = session.Find("OnHandText");
        var history = session.Find("MovementsGrid").AsGrid();
        Assert.Equal("100 on hand", onHand.Name);
        AppSession.WaitUntil(() => history.RowCount == 1, "the history shows the opening balance");

        Adjust(session, "25", "Delivery from supplier", "ReceiveStock");

        AppSession.WaitUntil(() => onHand.Name == "125 on hand", "the count shows 125");
        AppSession.WaitUntil(() => history.RowCount == 2, "the history shows the receipt");
        Assert.Contains(history.Rows, row => row.Cells.Any(c => c.Value == "Delivery from supplier"));

        Adjust(session, "5", "Bench job", "IssueStock");

        AppSession.WaitUntil(() => onHand.Name == "120 on hand", "the count shows 120");
        AppSession.WaitUntil(() => history.RowCount == 3, "the history shows the issue");
        var stored = Assert.Single(await new JsonInventoryRepository(session.DataFile).GetItemsAsync(), i => i.Sku == "BOLT-M6");
        Assert.Equal(120, stored.QuantityOnHand);
    }

    [Fact]
    public async Task Issuing_more_than_is_on_hand_shows_the_error_on_the_quantity_box()
    {
        using var session = await AppSession.StartAsync(KnownItems);
        var grid = session.OpenItems(3);
        ItemChangeUiTests.SelectAndEdit(session, grid, "TAPE-BLU");

        Adjust(session, "5", "Bench job", "IssueStock");

        var quantity = session.Find("AdjustQuantityBox");
        AppSession.WaitUntil(() => quantity.HelpText.Contains("Only 2 on hand"), "the quantity box shows the error");
        Assert.Equal("2 on hand", session.Find("OnHandText").Name);
        var stored = Assert.Single(await new JsonInventoryRepository(session.DataFile).GetItemsAsync(), i => i.Sku == "TAPE-BLU");
        Assert.Equal(2, stored.QuantityOnHand);
    }

    [Fact]
    public async Task Importing_a_csv_file_adds_its_items()
    {
        using var session = await AppSession.StartAsync(KnownItems);
        var grid = session.OpenItems(3);
        var file = session.PathFor("new-items.csv");
        await File.WriteAllTextAsync(
            file,
            "Sku,Name,Category,QuantityOnHand,ReorderLevel,UnitCost\r\n"
            + "NUT-M6,M6 nyloc nut,Fasteners,35,50,0.09\r\n"
            + "WASH-M6,M6 washer,Fasteners,200,40,0.03\r\n");

        session.Find("ImportItems").AsButton().Invoke();
        session.ChooseFile("Import items", file);

        var report = session.FindDialog("Import finished");
        Assert.Contains("Added 2, updated 0, skipped 0.", AppSession.TextOf(report));
        session.Press(report, "OK");

        AppSession.WaitUntil(() => grid.RowCount == 5, "the grid shows 5 rows");
        Assert.NotNull(AppSession.RowFor(grid, "WASH-M6"));
        var stored = await new JsonInventoryRepository(session.DataFile).GetItemsAsync();
        Assert.Equal(35, Assert.Single(stored, i => i.Sku == "NUT-M6").QuantityOnHand);
        Assert.Equal(200, Assert.Single(stored, i => i.Sku == "WASH-M6").QuantityOnHand);
    }

    [Fact]
    public async Task Exporting_writes_every_item_to_the_chosen_file()
    {
        using var session = await AppSession.StartAsync(KnownItems);
        var grid = session.OpenItems(3);
        session.Find("SearchBox").AsTextBox().Text = "tape";
        AppSession.WaitUntil(() => grid.RowCount == 1, "the grid is filtered to one row");
        var file = session.PathFor("export.csv");

        session.Find("ExportItems").AsButton().Invoke();
        session.ChooseFile("Export items", file);

        var report = session.FindDialog("Export finished");
        Assert.Contains($"Wrote 3 items to {file}.", AppSession.TextOf(report));
        session.Press(report, "OK");

        var contents = await ItemFile.ReadAsync(file);
        Assert.True(contents.IsValid, string.Join("; ", contents.Errors));
        Assert.Equal(["BOLT-M6", "GLUE-PVA", "TAPE-BLU"], contents.Records.Select(r => r.Sku).Order());
    }

    [Fact]
    public async Task Exporting_to_a_json_name_while_csv_is_selected_writes_json()
    {
        using var session = await AppSession.StartAsync(KnownItems);
        session.OpenItems(3);
        var file = session.PathFor("export.json");

        // The dialog opens with CSV selected, and on its own it would save this as export.json.csv.
        session.Find("ExportItems").AsButton().Invoke();
        session.ChooseFile("Export items", file);

        var report = session.FindDialog("Export finished");
        var text = AppSession.TextOf(report);
        Assert.Contains($"Wrote 3 items to {file}.", text);
        Assert.DoesNotContain(".json.csv", text);
        session.Press(report, "OK");

        Assert.False(File.Exists(file + ".csv"));
        Assert.StartsWith("[", (await File.ReadAllTextAsync(file)).TrimStart());
        var contents = await ItemFile.ReadAsync(file);
        Assert.True(contents.IsValid, string.Join("; ", contents.Errors));
        Assert.Equal(3, contents.Records.Count);
    }

    private static void Adjust(AppSession session, string quantity, string reason, string button)
    {
        session.Find("AdjustQuantityBox").AsTextBox().Text = quantity;
        session.Find("AdjustReasonBox").AsTextBox().Text = reason;
        var command = session.Find(button).AsButton();
        AppSession.WaitUntil(() => command.IsEnabled, $"{button} is enabled");
        command.Invoke();
    }
}
