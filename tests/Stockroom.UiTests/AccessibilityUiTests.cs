using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace Stockroom.UiTests;

/// <summary>
/// The labels above the text boxes are separate text, so a screen reader only knows what a box is for
/// if the box carries its own name. These tests read the names the way a screen reader does.
/// </summary>
public class AccessibilityUiTests
{
    [Fact]
    public async Task Every_text_box_on_the_new_item_form_has_a_name()
    {
        using var session = await AppSession.StartAsync(StockroomUiTests.KnownItems);
        session.OpenItems(3);
        session.Find("AddItem").AsButton().Invoke();
        AppSession.WaitUntil(() => session.Find("PageTitle").Name == "New item", "the editor opens");

        var boxes = session.Window.FindAllDescendants(cf => cf.ByControlType(ControlType.Edit));

        Assert.Equal(
            ["SKU", "Name", "Category (optional)", "Reorder at", "Unit cost", "Starting quantity"],
            boxes.Select(b => b.Name));
    }

    [Fact]
    public async Task The_stock_boxes_the_search_box_and_the_grids_have_names()
    {
        using var session = await AppSession.StartAsync(StockroomUiTests.KnownItems);

        // The app opens on the dashboard, and TAPE-BLU is below its reorder level, so the list shows.
        Assert.Equal("Needs reordering", session.Find("LowStockGrid").Name);

        var grid = session.OpenItems(3);

        Assert.Equal("Search SKU, name or category", session.Find("SearchBox").Name);
        Assert.Equal("Items", grid.Name);

        ItemChangeUiTests.SelectAndEdit(session, grid, "BOLT-M6");

        Assert.Equal("Quantity", session.Find("AdjustQuantityBox").Name);
        Assert.Equal("Reason", session.Find("AdjustReasonBox").Name);
        Assert.Equal("History", session.Find("MovementsGrid").Name);
    }
}
