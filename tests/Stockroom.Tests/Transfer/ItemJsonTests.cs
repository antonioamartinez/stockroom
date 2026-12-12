using Stockroom.Core.Transfer;
using Stockroom.Tests.TestDoubles;

namespace Stockroom.Tests.Transfer;

public class ItemJsonTests
{
    [Fact]
    public void Round_trips_every_field_without_ids()
    {
        var item = TestData.Item(sku: "BOLT-M6", name: "M6 hex bolt", category: "Fasteners", quantity: 240, reorderLevel: 50, unitCost: 0.18m);

        var json = ItemJson.Write([item]);
        var contents = ItemJson.Read(json);

        Assert.DoesNotContain(item.Id.ToString(), json);
        Assert.Contains("\"quantityOnHand\": 240", json);
        Assert.Equal([new ItemRecord("BOLT-M6", "M6 hex bolt", "Fasteners", 240, 50, 0.18m)], contents.Records);
    }

    [Fact]
    public void Missing_optional_fields_default_to_empty_or_zero()
    {
        var contents = ItemJson.Read("""[{ "sku": "NUT-M6", "name": "M6 nut" }]""");

        Assert.Equal([new ItemRecord("NUT-M6", "M6 nut", "", 0, 0, 0m)], contents.Records);
    }

    [Fact]
    public void Reports_every_bad_item_by_position_and_imports_nothing()
    {
        var contents = ItemJson.Read("""
            [
              { "sku": "BOLT-M6", "name": "Bolt" },
              { "sku": "BOLT-M6", "name": "" },
              null,
              { "sku": "TAPE", "name": "Tape", "unitCost": -1 }
            ]
            """);

        Assert.Empty(contents.Records);
        Assert.Equal(
            [
                "Item 2: Name is required.",
                "Item 2: SKU BOLT-M6 is also used at 1.",
                "Item 3: Expected an object, found null.",
                "Item 4: UnitCost must be a number of 0 or more with a dot for decimals, not \"-1\".",
            ],
            contents.Errors);
    }

    [Theory]
    [InlineData("""{ "sku": "A", "name": "B" }""")]
    [InlineData("""[{ "sku": "A", "name": "B", "colour": "red" }]""")]
    [InlineData("""[{ "sku": "A", "name": "B", "quantityOnHand": "12" }]""")]
    [InlineData("""[{ "sku": "A", "name": "B", "quantityOnHand": 1.5 }]""")]
    [InlineData("not json")]
    [InlineData("null")]
    public void Refuses_a_file_that_is_not_an_array_of_items(string json)
    {
        var contents = ItemJson.Read(json);

        Assert.False(contents.IsValid);
        Assert.Empty(contents.Records);
    }
}
