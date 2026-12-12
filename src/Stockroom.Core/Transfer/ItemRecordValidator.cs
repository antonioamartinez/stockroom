using System.Globalization;
using Stockroom.Core.Services;

namespace Stockroom.Core.Transfer;

/// <summary>
/// Checks rows read from a file against the same rules as the item editor, and catches a SKU
/// that appears twice in one file. Every problem is collected, so the user can fix a file in one
/// pass instead of one error at a time.
/// </summary>
internal sealed class ItemRecordValidator
{
    private readonly List<ItemRecord> _records = [];
    private readonly List<(int Position, string Message)> _errors = [];
    private readonly Dictionary<string, int> _firstSeen = new(StringComparer.OrdinalIgnoreCase);

    public void AddError(int position, string message) => _errors.Add((position, message));

    public void Add(int position, string? sku, string? name, string? category, string? quantity, string? reorderLevel, string? unitCost)
    {
        var problems = new List<string>();
        sku = (sku ?? "").Trim();
        name = (name ?? "").Trim();
        category = (category ?? "").Trim();

        AddIfNotNull(problems, ItemRules.CheckSku(sku));
        AddIfNotNull(problems, ItemRules.CheckName(name));
        AddIfNotNull(problems, ItemRules.CheckCategory(category));
        var parsedQuantity = ParseWholeNumber(quantity, "QuantityOnHand", problems);
        var parsedReorder = ParseWholeNumber(reorderLevel, "ReorderLevel", problems);
        var parsedCost = ParseAmount(unitCost, problems);

        if (sku.Length > 0)
        {
            if (_firstSeen.TryGetValue(sku, out var first))
            {
                problems.Add($"SKU {sku} is also used at {first}.");
            }
            else
            {
                _firstSeen[sku] = position;
            }
        }

        if (problems.Count > 0)
        {
            foreach (var problem in problems)
            {
                _errors.Add((position, problem));
            }

            return;
        }

        _records.Add(new ItemRecord(sku, name, category, parsedQuantity, parsedReorder, parsedCost));
    }

    /// <param name="positionLabel">"Line" for CSV, "Item" for JSON.</param>
    public ItemFileContents ToContents(string positionLabel)
    {
        if (_errors.Count > 0)
        {
            return new ItemFileContents([], _errors.Select(e => $"{positionLabel} {e.Position}: {e.Message}").ToList());
        }

        return new ItemFileContents(_records, []);
    }

    private static void AddIfNotNull(List<string> problems, string? problem)
    {
        if (problem is not null)
        {
            problems.Add(problem);
        }
    }

    private static int ParseWholeNumber(string? text, string column, List<string> problems)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= 0)
        {
            return value;
        }

        problems.Add($"{column} must be a whole number, 0 or more, not \"{text.Trim()}\".");
        return 0;
    }

    private static decimal ParseAmount(string? text, List<string> problems)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        if (decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var value) && value >= 0)
        {
            return value;
        }

        problems.Add($"UnitCost must be a number of 0 or more with a dot for decimals, not \"{text.Trim()}\".");
        return 0;
    }
}
