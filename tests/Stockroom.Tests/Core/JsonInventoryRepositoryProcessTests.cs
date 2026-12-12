using System.Diagnostics;
using Stockroom.Core.Persistence;

namespace Stockroom.Tests.Core;

/// <summary>
/// Two real processes writing one inventory file at the same time. Each runs Stockroom.StoreWriter,
/// which saves items of its own and races the other for a set of shared SKUs.
/// </summary>
public sealed class JsonInventoryRepositoryProcessTests : IDisposable
{
    private const int OwnItems = 40;
    private const int ContestedSkus = 40;

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "stockroom-tests", Guid.NewGuid().ToString("N"));

    public JsonInventoryRepositoryProcessTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task Two_processes_writing_one_file_lose_nothing_and_never_share_a_sku()
    {
        var dataFile = Path.Combine(_directory, "inventory.json");
        var startSignal = Path.Combine(_directory, "start");

        using var first = StartWriter(dataFile, startSignal, "A");
        using var second = StartWriter(dataFile, startSignal, "B");
        await File.WriteAllTextAsync(startSignal, "go");

        var outputs = await Task.WhenAll(WaitForAsync(first), WaitForAsync(second));

        var claimed = outputs.Sum(o => int.Parse(o.Trim().Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(ContestedSkus, claimed);

        var items = await new JsonInventoryRepository(dataFile).GetItemsAsync();
        Assert.Equal(OwnItems, items.Count(i => i.Sku.StartsWith("A-", StringComparison.Ordinal)));
        Assert.Equal(OwnItems, items.Count(i => i.Sku.StartsWith("B-", StringComparison.Ordinal)));
        Assert.Equal(ContestedSkus, items.Count(i => i.Sku.StartsWith("SHARED-", StringComparison.Ordinal)));
        Assert.Equal(items.Count, items.Select(i => i.Sku).Distinct(StringComparer.OrdinalIgnoreCase).Count());

        // Every own item was saved with one unit, so each must still have its opening balance movement.
        var repository = new JsonInventoryRepository(dataFile);
        foreach (var item in items.Where(i => !i.Sku.StartsWith("SHARED-", StringComparison.Ordinal)))
        {
            Assert.Single(await repository.GetMovementsAsync(item.Id));
        }
    }

    private static Process StartWriter(string dataFile, string startSignal, string name)
    {
        var writer = Path.Combine(AppContext.BaseDirectory, "Stockroom.StoreWriter.dll");
        Assert.True(File.Exists(writer), $"{writer} was not built next to the tests.");

        // dotnet test sets DOTNET_HOST_PATH to the dotnet executable that is running the tests.
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } path ? path : "dotnet";
        var start = new ProcessStartInfo(host)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in new[] { "exec", writer, dataFile, startSignal, name, $"{OwnItems}", $"{ContestedSkus}" })
        {
            start.ArgumentList.Add(argument);
        }

        return Process.Start(start) ?? throw new InvalidOperationException("The writer process did not start.");
    }

    private static async Task<string> WaitForAsync(Process process)
    {
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await process.WaitForExitAsync(timeout.Token);

        Assert.True(process.ExitCode == 0, $"Writer exited with {process.ExitCode}: {await error}");
        return await output;
    }
}
