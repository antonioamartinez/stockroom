using Stockroom.Core.Transfer;
using Stockroom.Tests.TestDoubles;

namespace Stockroom.Tests.Transfer;

public class ItemCsvTests
{
    private const string Header = "Sku,Name,Category,QuantityOnHand,ReorderLevel,UnitCost\r\n";

    [Fact]
    public void Writes_a_header_and_one_line_per_item_with_invariant_numbers()
    {
        var csv = ItemCsv.Write([TestData.Item(sku: "BOLT-M6", name: "M6 hex bolt", category: "Fasteners", quantity: 240, reorderLevel: 50, unitCost: 0.18m)]);

        Assert.Equal(Header + "BOLT-M6,M6 hex bolt,Fasteners,240,50,0.18\r\n", csv);
    }

    [Fact]
    public void Quotes_values_with_commas_quotes_or_line_breaks()
    {
        var csv = ItemCsv.Write([TestData.Item(name: "Glue, \"PVA\"\n500 ml")]);

        Assert.Contains("\"Glue, \"\"PVA\"\"\n500 ml\"", csv);
    }

    [Theory]
    [InlineData("=HYPERLINK(\"x\")")]
    [InlineData("+1")]
    [InlineData("@SUM(A1)")]
    [InlineData("'=x")]
    [InlineData("''+1")]
    [InlineData("'plain")]
    public void Exported_values_that_look_like_formulas_are_defused_and_survive_a_round_trip(string name)
    {
        var item = TestData.Item(name: name);

        var csv = ItemCsv.Write([item]);
        Assert.DoesNotContain("," + name, csv);

        var record = Assert.Single(ItemCsv.Read(csv).Records);
        Assert.Equal(name, record.Name);
    }

    [Fact]
    public void Round_trips_every_field()
    {
        var items = new[]
        {
            TestData.Item(sku: "BOLT-M6", name: "M6 hex bolt", category: "Fasteners", quantity: 240, reorderLevel: 50, unitCost: 0.18m),
            TestData.Item(sku: "GLUE", name: "Glue, \"PVA\"", category: "", quantity: 0, reorderLevel: 2, unitCost: 7.4m),
        };

        var contents = ItemCsv.Read(ItemCsv.Write(items));

        Assert.True(contents.IsValid, string.Join("; ", contents.Errors));
        Assert.Equal(
            items.Select(i => new ItemRecord(i.Sku, i.Name, i.Category, i.QuantityOnHand, i.ReorderLevel, i.UnitCost)),
            contents.Records);
    }

    [Fact]
    public void Columns_can_come_in_any_order_and_optional_ones_can_be_left_out()
    {
        var contents = ItemCsv.Read("name,SKU\nM6 nut,NUT-M6\n\n");

        Assert.Equal([new ItemRecord("NUT-M6", "M6 nut", "", 0, 0, 0m)], contents.Records);
    }

    [Fact]
    public void Reports_every_bad_row_with_its_line_number_and_imports_nothing()
    {
        var csv = Header
            + "BOLT-M6,M6 bolt,Fasteners,10,5,0.25\n"
            + ",No SKU,,1,1,1\n"
            + "NUT M6,Nut,,-3,1,abc\n"
            + "bolt-m6,Duplicate,,1,1,1\n"
            + "TAPE,Tape,,1,1\n";

        var contents = ItemCsv.Read(csv);

        Assert.Empty(contents.Records);
        Assert.Equal(
            [
                "Line 3: SKU is required.",
                "Line 4: SKU can only contain letters, digits and dashes.",
                "Line 4: QuantityOnHand must be a whole number, 0 or more, not \"-3\".",
                "Line 4: UnitCost must be a number of 0 or more with a dot for decimals, not \"abc\".",
                "Line 5: SKU bolt-m6 is also used at 2.",
                "Line 6: Expected 6 values, one per column, but found 5.",
            ],
            contents.Errors);
    }

    [Fact]
    public void A_quoted_value_spanning_lines_keeps_later_line_numbers_right()
    {
        var csv = Header + "A,\"Two\nlines\",,1,1,1\n,Missing SKU,,1,1,1\n";

        Assert.Equal(["Line 4: SKU is required."], ItemCsv.Read(csv).Errors);
    }

    [Theory]
    [InlineData("", "The file is empty")]
    [InlineData("Sku,Name,Colour\n", "unknown column \"Colour\"")]
    [InlineData("Sku,Category\n", "the Name column is missing")]
    [InlineData("Sku,Name,sku\n", "column Sku appears twice")]
    [InlineData("Sku,Name\n\"A,B\n", "a quoted value is never closed")]
    [InlineData("Sku,Name\nA\"B,C\n", "a quote inside a value must be doubled")]
    public void Refuses_a_malformed_file(string csv, string expected)
    {
        var contents = ItemCsv.Read(csv);

        Assert.False(contents.IsValid);
        Assert.Contains(contents.Errors, e => e.Contains(expected, StringComparison.Ordinal));
    }
}
