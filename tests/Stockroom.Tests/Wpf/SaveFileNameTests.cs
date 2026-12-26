using Stockroom.Wpf.Services;

namespace Stockroom.Tests.Wpf;

public class SaveFileNameTests
{
    private const string Filter = "CSV file (*.csv)|*.csv|JSON file (*.json)|*.json";

    [Theory]
    [InlineData(@"C:\exports\export.json.csv", @"C:\exports\export.json")]
    [InlineData(@"C:\exports\export.csv.json", @"C:\exports\export.csv")]
    [InlineData(@"C:\exports\Export.JSON.csv", @"C:\exports\Export.JSON")]
    public void A_typed_extension_from_the_filter_wins_over_the_one_the_dialog_added(string fromDialog, string expected)
    {
        Assert.Equal(expected, SaveFileName.WithoutAddedExtension(fromDialog, Filter));
    }

    [Theory]
    [InlineData(@"C:\exports\export.csv")]
    [InlineData(@"C:\exports\export.json")]
    [InlineData(@"C:\exports\export.csv.csv")]
    [InlineData(@"C:\exports\export.txt.csv")]
    [InlineData(@"C:\exports\export.json.txt")]
    [InlineData(@"C:\exports\export")]
    public void Any_other_name_is_left_alone(string fromDialog)
    {
        Assert.Equal(fromDialog, SaveFileName.WithoutAddedExtension(fromDialog, Filter));
    }

    [Fact]
    public void Extensions_listed_together_in_one_filter_entry_count()
    {
        Assert.Equal(
            "export.json",
            SaveFileName.WithoutAddedExtension("export.json.csv", "Item files (*.csv;*.json)|*.csv;*.json"));
    }
}
