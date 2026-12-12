using Stockroom.Core.Transfer;
using Stockroom.Tests.TestDoubles;

namespace Stockroom.Tests.Transfer;

public sealed class ItemFileTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "stockroom-tests", Guid.NewGuid().ToString("N"));

    public ItemFileTests() => Directory.CreateDirectory(_directory);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public async Task Csv_is_written_as_utf8_with_a_byte_order_mark_and_reads_back()
    {
        var path = Path.Combine(_directory, "items.csv");

        await ItemFile.WriteAsync(path, [TestData.Item(sku: "WASH-6", name: "Ø 6 mm washer")]);

        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, (await File.ReadAllBytesAsync(path))[..3]);
        Assert.Equal("Ø 6 mm washer", Assert.Single((await ItemFile.ReadAsync(path)).Records).Name);
    }
}
