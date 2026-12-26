using System.IO;

namespace Stockroom.Wpf;

/// <summary>
/// Appends unexpected errors, with their stack traces, to a text file next to the data file. A
/// message box only shows the message, so this is what to read when someone reports a problem.
/// It uses nothing from WPF, so the unit tests compile this file in and test it on any system.
/// </summary>
internal sealed class ErrorLog
{
    /// <summary>When the log passes this size it is moved to <see cref="PreviousFilePath"/> and a new one is started.</summary>
    public const long DefaultMaxBytes = 1024 * 1024;

    private readonly TimeProvider _time;
    private readonly long _maxBytes;
    private readonly Lock _gate = new();

    public ErrorLog(string filePath, TimeProvider time, long maxBytes = DefaultMaxBytes)
    {
        FilePath = filePath;
        PreviousFilePath = filePath + ".old";
        _time = time;
        _maxBytes = maxBytes;
    }

    /// <summary>The log for a data file: the same path with <c>.log</c> added, like its lock file.</summary>
    public static string PathFor(string dataFile) => dataFile + ".log";

    public string FilePath { get; }

    /// <summary>The log before the last time it grew too big. Only one old log is kept.</summary>
    public string PreviousFilePath { get; }

    /// <summary>The line added to an error message so the user knows where to look.</summary>
    public string DetailsNote => $"The details are in {FilePath}.";

    /// <summary>
    /// Writes the time, what was happening and the full exception. Never throws: it runs inside the
    /// app's last-chance error handlers, and failing to log must not hide the error being logged.
    /// </summary>
    public void Write(string context, Exception exception)
    {
        try
        {
            lock (_gate)
            {
                var directory = Path.GetDirectoryName(Path.GetFullPath(FilePath));
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                var existing = new FileInfo(FilePath);
                if (existing.Exists && existing.Length >= _maxBytes)
                {
                    File.Move(FilePath, PreviousFilePath, overwrite: true);
                }

                File.AppendAllText(FilePath, $"{_time.GetLocalNow():O} {context}{Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}");
            }
        }
        catch (Exception)
        {
            // Another copy of the app may be writing the log, or the folder may be read-only. The
            // caller is already handling a failure, so this one is dropped.
        }
    }
}
