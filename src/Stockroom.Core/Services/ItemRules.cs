namespace Stockroom.Core.Services;

/// <summary>
/// Field rules for an item's text, shared by the editor and by import so a file can't bring in
/// anything the form would refuse. Each check returns null when the value is fine, or the message
/// to show.
/// </summary>
public static class ItemRules
{
    public const int MaxSkuLength = 20;
    public const int MaxNameLength = 80;
    public const int MaxCategoryLength = 40;

    public static string? CheckSku(string sku) =>
        CheckText(sku, "SKU", MaxSkuLength, required: true)
        ?? (sku.Trim().All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ? null : "SKU can only contain letters, digits and dashes.");

    public static string? CheckName(string name) => CheckText(name, "Name", MaxNameLength, required: true);

    public static string? CheckCategory(string category) => CheckText(category, "Category", MaxCategoryLength, required: false);

    private static string? CheckText(string value, string label, int maxLength, bool required)
    {
        var trimmed = value.Trim();
        if (required && trimmed.Length == 0)
        {
            return $"{label} is required.";
        }

        return trimmed.Length > maxLength ? $"{label} must be {maxLength} characters or fewer." : null;
    }
}
