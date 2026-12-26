using System.IO;

namespace Stockroom.Wpf.Services;

/// <summary>
/// Undoes an extension the Windows save dialog added. With CSV selected, typing "export.json" comes
/// back as "export.json.csv", because the dialog appends the selected type's extension whenever the
/// typed one differs. It uses nothing from WPF, so the unit tests compile this file in.
/// </summary>
internal static class SaveFileName
{
    /// <summary>
    /// Drops the last extension when it and the one before it are both offered by <paramref name="filter"/>,
    /// so the extension the user typed decides the format. Any other name comes back unchanged.
    /// </summary>
    public static string WithoutAddedExtension(string fileName, string filter)
    {
        var added = Path.GetExtension(fileName);
        var typed = Path.GetExtension(fileName[..^added.Length]);
        var offered = filter.Split('|')
            .Where((_, index) => index % 2 == 1)
            .SelectMany(patterns => patterns.Split(';'))
            .Select(pattern => Path.GetExtension(pattern.Trim()))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return typed.Length > 0
            && !typed.Equals(added, StringComparison.OrdinalIgnoreCase)
            && offered.Contains(added)
            && offered.Contains(typed)
                ? fileName[..^added.Length]
                : fileName;
    }
}
