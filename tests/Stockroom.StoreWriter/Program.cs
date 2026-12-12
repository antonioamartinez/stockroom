using Stockroom.Core.Models;
using Stockroom.Core.Persistence;
using Stockroom.Core.Services;

// Usage: Stockroom.StoreWriter <data file> <start signal file> <writer name> <own items> <contested SKUs>
//
// Waits until the start signal file exists, so two writers begin together, then saves <own items>
// items with SKUs unique to this writer and tries to claim <contested SKUs> SKUs that the other
// writer is claiming too. Prints how many contested SKUs it won, as "claimed N".
if (args.Length != 5)
{
    Console.Error.WriteLine("Expected: <data file> <start signal file> <writer name> <own items> <contested SKUs>");
    return 2;
}

var (dataFile, startSignal, writer) = (args[0], args[1], args[2]);
var ownItems = int.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture);
var contested = int.Parse(args[4], System.Globalization.CultureInfo.InvariantCulture);

var deadline = DateTime.UtcNow.AddSeconds(30);
while (!File.Exists(startSignal))
{
    if (DateTime.UtcNow > deadline)
    {
        Console.Error.WriteLine("The start signal never came.");
        return 3;
    }

    await Task.Delay(5);
}

var inventory = new InventoryService(new JsonInventoryRepository(dataFile, TimeSpan.FromSeconds(60)), TimeProvider.System);
var claimed = 0;

// Interleave the two kinds of write so both writers hit the file at the same time throughout.
for (var i = 0; i < Math.Max(ownItems, contested); i++)
{
    if (i < ownItems)
    {
        var own = await inventory.SaveItemAsync(new InventoryItem { Sku = $"{writer}-{i}", Name = $"{writer} item {i}", QuantityOnHand = 1 }, isNew: true);
        if (!own.Succeeded)
        {
            Console.Error.WriteLine($"Saving {writer}-{i} failed: {own.Error}");
            return 4;
        }
    }

    if (i < contested)
    {
        var shared = await inventory.SaveItemAsync(new InventoryItem { Sku = $"SHARED-{i}", Name = $"Claimed by {writer}" }, isNew: true);
        if (shared.Succeeded)
        {
            claimed++;
        }
    }
}

Console.WriteLine($"claimed {claimed}");
return 0;
