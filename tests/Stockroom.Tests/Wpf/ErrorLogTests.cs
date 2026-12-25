using Stockroom.Tests.TestDoubles;
using Stockroom.Wpf;

namespace Stockroom.Tests.Wpf;

public sealed class ErrorLogTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "stockroom-tests", Guid.NewGuid().ToString("N"));

    private string LogPath => Path.Combine(_directory, "inventory.json.log");

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void The_log_sits_beside_the_data_file()
    {
        var dataFile = Path.Combine(_directory, "inventory.json");

        Assert.Equal(dataFile + ".log", ErrorLog.PathFor(dataFile));
    }

    [Fact]
    public void Writes_the_time_what_was_happening_and_the_stack_trace()
    {
        var clock = new FixedTimeProvider();
        var log = new ErrorLog(LogPath, clock);

        log.Write("Command failed", Thrown(new IOException("The disk is full.")));

        var text = File.ReadAllText(LogPath);
        Assert.StartsWith(clock.GetLocalNow().ToString("O"), text);
        Assert.Contains("Command failed", text);
        Assert.Contains("System.IO.IOException: The disk is full.", text);
        Assert.Contains(nameof(Thrown), text);
    }

    [Fact]
    public void Adds_to_the_end_of_the_log()
    {
        var log = new ErrorLog(LogPath, new FixedTimeProvider());

        log.Write("First", new InvalidOperationException("one"));
        log.Write("Second", new InvalidOperationException("two"));

        var text = File.ReadAllText(LogPath);
        Assert.True(text.IndexOf("one", StringComparison.Ordinal) < text.IndexOf("two", StringComparison.Ordinal));
    }

    [Fact]
    public void Starts_a_new_log_when_the_old_one_is_too_big_and_keeps_one_old_log()
    {
        var log = new ErrorLog(LogPath, new FixedTimeProvider(), maxBytes: 100);

        log.Write("First", new InvalidOperationException(new string('a', 200)));
        log.Write("Second", new InvalidOperationException("two"));

        Assert.Contains("two", File.ReadAllText(LogPath));
        Assert.DoesNotContain("aaaa", File.ReadAllText(LogPath));
        Assert.Contains("aaaa", File.ReadAllText(log.PreviousFilePath));
    }

    [Fact]
    public void Never_throws_when_the_log_cannot_be_written()
    {
        // A file where the folder should be makes the folder impossible to create.
        Directory.CreateDirectory(_directory);
        var blocker = Path.Combine(_directory, "not-a-folder");
        File.WriteAllText(blocker, "");
        var log = new ErrorLog(Path.Combine(blocker, "inventory.json.log"), new FixedTimeProvider());

        log.Write("Command failed", new InvalidOperationException("boom"));

        Assert.False(Directory.Exists(blocker));
    }

    [Fact]
    public void Tells_the_user_where_the_details_are()
    {
        var log = new ErrorLog(LogPath, new FixedTimeProvider());

        Assert.Equal($"The details are in {LogPath}.", log.DetailsNote);
    }

    private static Exception Thrown(Exception exception)
    {
        try
        {
            throw exception;
        }
        catch (Exception caught)
        {
            return caught;
        }
    }
}
