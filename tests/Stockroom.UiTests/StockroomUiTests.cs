using FlaUI.Core.AutomationElements;
using Stockroom.Core.Models;
using Stockroom.Core.Persistence;

// Each test starts its own copy of the app. Running them one at a time keeps windows from
// competing for the desktop.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Stockroom.UiTests;

/// <summary>
/// Drives the real app through Windows UI Automation. These are the checks that need the XAML:
/// that bindings, templates and commands are wired up, which the view model tests cannot see.
/// </summary>
public class StockroomUiTests
{
    internal static readonly InventoryItem[] KnownItems =
    [
        new() { Sku = "BOLT-M6", Name = "M6 hex bolt", Category = "Fasteners", QuantityOnHand = 100, ReorderLevel = 20, UnitCost = 0.18m },
        new() { Sku = "TAPE-BLU", Name = "Painter's tape", Category = "Consumables", QuantityOnHand = 2, ReorderLevel = 5, UnitCost = 4.25m },
        new() { Sku = "GLUE-PVA", Name = "Wood glue", Category = "Consumables", QuantityOnHand = 9, ReorderLevel = 3, UnitCost = 7.40m },
    ];

    [Fact]
    public async Task Opens_on_the_dashboard_with_the_sample_data_on_first_run()
    {
        using var session = await AppSession.StartAsync();

        Assert.Equal("Stockroom", session.Window.Title);
        Assert.Equal("Dashboard", session.Find("PageTitle").Name);
        Assert.Equal("6", session.Find("DashboardItemCount").Name);
        Assert.True(File.Exists(session.DataFile));
    }

    [Fact]
    public async Task Items_page_lists_every_stored_item()
    {
        using var session = await AppSession.StartAsync(KnownItems);

        session.Find("NavItems").AsButton().Invoke();

        var grid = session.Find("ItemsGrid").AsGrid();
        AppSession.WaitUntil(() => grid.RowCount == 3, "the grid shows 3 rows");
        Assert.Equal("Showing 3 of 3 items", session.Find("ItemsSummary").Name);
    }

    [Fact]
    public async Task Adding_an_item_saves_it_and_shows_it_in_the_list()
    {
        using var session = await AppSession.StartAsync(KnownItems);
        session.Find("NavItems").AsButton().Invoke();
        var grid = session.Find("ItemsGrid").AsGrid();
        AppSession.WaitUntil(() => grid.RowCount == 3, "the grid shows 3 rows");

        session.Find("AddItem").AsButton().Invoke();
        AppSession.WaitUntil(() => session.Find("PageTitle").Name == "New item", "the editor opens");
        session.Find("SkuBox").AsTextBox().Text = "NUT-M6";
        session.Find("NameBox").AsTextBox().Text = "M6 nyloc nut";
        session.Find("CategoryBox").AsTextBox().Text = "Fasteners";
        session.Find("UnitCostBox").AsTextBox().Text = "0.09";
        session.Find("OpeningQuantityBox").AsTextBox().Text = "35";
        var save = session.Find("SaveItem").AsButton();
        AppSession.WaitUntil(() => save.IsEnabled, "Save is enabled");
        save.Invoke();

        AppSession.WaitUntil(() => session.Find("PageTitle").Name == "Items", "the list is back");
        grid = session.Find("ItemsGrid").AsGrid();
        AppSession.WaitUntil(() => grid.RowCount == 4, "the grid shows 4 rows");
        Assert.Contains(grid.Rows, row => row.Cells.Any(cell => cell.Value == "NUT-M6"));

        var stored = await new JsonInventoryRepository(session.DataFile).GetItemsAsync();
        var nut = Assert.Single(stored, i => i.Sku == "NUT-M6");
        Assert.Equal(35, nut.QuantityOnHand);
    }

    [Fact]
    public async Task Typing_in_the_search_box_filters_the_grid()
    {
        using var session = await AppSession.StartAsync(KnownItems);
        session.Find("NavItems").AsButton().Invoke();
        var grid = session.Find("ItemsGrid").AsGrid();
        AppSession.WaitUntil(() => grid.RowCount == 3, "the grid shows 3 rows");

        session.Find("SearchBox").AsTextBox().Text = "consumables";

        AppSession.WaitUntil(() => grid.RowCount == 2, "the grid shows the 2 consumables");
        Assert.Equal("Showing 2 of 3 items", session.Find("ItemsSummary").Name);

        session.Find("SearchBox").AsTextBox().Text = "tape";

        AppSession.WaitUntil(() => grid.RowCount == 1, "the grid shows only the tape");
        Assert.Contains(grid.Rows[0].Cells, cell => cell.Value == "TAPE-BLU");
    }

    [Fact]
    public async Task A_search_that_matches_nothing_says_so()
    {
        using var session = await AppSession.StartAsync(KnownItems);
        var grid = session.OpenItems(3);

        session.Find("SearchBox").AsTextBox().Text = "no such part";

        AppSession.WaitUntil(() => grid.RowCount == 0, "the grid is empty");
        Assert.Equal("No items match the search or filter.", session.Find("ItemsEmpty").Name);
    }

    [Fact]
    public async Task Low_stock_box_filters_the_grid()
    {
        using var session = await AppSession.StartAsync(KnownItems);
        session.Find("NavItems").AsButton().Invoke();
        var grid = session.Find("ItemsGrid").AsGrid();
        AppSession.WaitUntil(() => grid.RowCount == 3, "the grid shows 3 rows");

        session.Find("LowStockOnly").AsCheckBox().IsChecked = true;

        AppSession.WaitUntil(() => grid.RowCount == 1, "the grid shows only the low stock item");
        Assert.Equal("Showing 1 of 3 items", session.Find("ItemsSummary").Name);
    }
}
