namespace Stockroom.Wpf;

/// <summary>
/// Reads the app's command line. It uses nothing from WPF, so the unit tests compile this file in
/// and test it on any system.
/// </summary>
internal static class CommandLine
{
    public const string DataFileOption = "--data-file";

    /// <summary>
    /// <c>--data-file &lt;path&gt;</c> runs the app on another inventory file. The UI tests use it so
    /// each run starts from a known file and never touches the user's own data. Returns null when
    /// the option is not given. The option name ignores case, so <c>--Data-File</c> works too. Throws
    /// when it is given without a path, or written another way such as <c>--data-file=x.json</c>, so a
    /// broken command line can't fall back to the user's real inventory.json.
    /// </summary>
    public static string? DataFile(string[] args)
    {
        if (args.FirstOrDefault(IsMisspeltDataFileOption) is { } misspelt)
        {
            throw new ArgumentException(
                $"{misspelt} is not an option. Write {DataFileOption}, a space, then the path of an inventory file.", nameof(args));
        }

        var index = Array.FindIndex(args, IsDataFileOption);
        if (index < 0)
        {
            return null;
        }

        if (index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]))
        {
            throw new ArgumentException($"{DataFileOption} needs the path of an inventory file after it.", nameof(args));
        }

        return System.IO.Path.GetFullPath(args[index + 1]);
    }

    private static bool IsDataFileOption(string arg) => string.Equals(arg, DataFileOption, StringComparison.OrdinalIgnoreCase);

    private static bool IsMisspeltDataFileOption(string arg) =>
        arg.StartsWith(DataFileOption, StringComparison.OrdinalIgnoreCase) && !IsDataFileOption(arg);
}
