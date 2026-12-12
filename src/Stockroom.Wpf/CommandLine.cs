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
    /// the option is not given. Throws when it is given without a path, so a broken command line
    /// can't fall back to the user's real inventory.json.
    /// </summary>
    public static string? DataFile(string[] args)
    {
        var index = Array.IndexOf(args, DataFileOption);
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
}
