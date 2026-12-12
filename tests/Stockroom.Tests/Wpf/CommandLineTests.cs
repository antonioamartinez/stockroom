using Stockroom.Wpf;

namespace Stockroom.Tests.Wpf;

public class CommandLineTests
{
    [Fact]
    public void No_data_file_option_means_the_default_file()
    {
        Assert.Null(CommandLine.DataFile([]));
    }

    [Fact]
    public void The_data_file_option_gives_the_full_path_after_it()
    {
        Assert.Equal(Path.GetFullPath("test.json"), CommandLine.DataFile(["--data-file", "test.json"]));
    }

    [Theory]
    [InlineData("--Data-File")]
    [InlineData("--DATA-FILE")]
    public void The_data_file_option_ignores_case(string option)
    {
        Assert.Equal(Path.GetFullPath("test.json"), CommandLine.DataFile([option, "test.json"]));
    }

    [Theory]
    [InlineData("--data-file=x.json")]
    [InlineData("--data-file=C:\\x.json")]
    [InlineData("--Data-File=x.json")]
    [InlineData("--data-file:x.json")]
    [InlineData("--data-files")]
    public void A_data_file_option_written_another_way_fails_instead_of_using_the_real_file(string option)
    {
        var error = Assert.Throws<ArgumentException>(() => CommandLine.DataFile([option]));
        Assert.Contains($"{option} is not an option", error.Message);
    }

    [Fact]
    public void A_misspelt_data_file_option_fails_even_next_to_a_correct_one()
    {
        var error = Assert.Throws<ArgumentException>(() => CommandLine.DataFile(["--data-file", "a.json", "--data-file=b.json"]));
        Assert.Contains("--data-file=b.json is not an option", error.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void The_data_file_option_without_a_path_fails_instead_of_using_the_real_file(string? path)
    {
        string[] args = path is null ? ["--data-file"] : ["--data-file", path];

        var error = Assert.Throws<ArgumentException>(() => CommandLine.DataFile(args));
        Assert.Contains("--data-file needs the path", error.Message);
    }
}
