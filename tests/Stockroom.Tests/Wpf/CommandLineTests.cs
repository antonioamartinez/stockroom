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
