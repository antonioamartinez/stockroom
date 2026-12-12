using System.Text.Json;

namespace Stockroom.Core.Persistence;

/// <summary>
/// Stores the inventory as one JSON file that several processes can share. Every read and write
/// holds an exclusive lock on a lock file next to the data file and reloads the document under it,
/// so a check such as a unique SKU always sees the latest stored state and a write from one process
/// never drops another process's changes to other items. Edits to the same item are not merged: if
/// two processes save changes to one item's details, the last save wins. Writes go to a temporary
/// file that then replaces the real one, so a crash mid-write leaves the previous file intact
/// instead of a truncated one.
/// </summary>
public sealed class JsonInventoryRepository : DocumentInventoryRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(20);

    private readonly TimeSpan _lockTimeout;

    /// <param name="filePath">The data file. The lock file is the same path with <c>.lock</c> added.</param>
    /// <param name="lockTimeout">How long to wait for another process to release the file before giving up. Ten seconds by default.</param>
    public JsonInventoryRepository(string filePath, TimeSpan? lockTimeout = null)
    {
        FilePath = filePath;
        LockFilePath = filePath + ".lock";
        _lockTimeout = lockTimeout ?? TimeSpan.FromSeconds(10);
    }

    public string FilePath { get; }

    /// <summary>
    /// Held open with no sharing while the data file is read or written. It is left in place
    /// afterwards: deleting it would let a process that already opened it race one that creates a new one.
    /// </summary>
    public string LockFilePath { get; }

    protected override bool IsSharedWithOtherProcesses => true;

    protected override async Task<IDisposable?> AcquireStoreLockAsync(CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(LockFilePath));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var deadline = DateTime.UtcNow + _lockTimeout;
        while (true)
        {
            try
            {
                // FileShare.None is an exclusive share mode on Windows and an exclusive flock on Linux and macOS.
                return new FileStream(LockFilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTime.UtcNow < deadline)
            {
                await Task.Delay(RetryDelay, cancellationToken).ConfigureAwait(false);
            }
            catch (IOException ex)
            {
                throw new IOException(
                    $"The inventory file is in use by another process and was not released within {_lockTimeout.TotalSeconds:0.#} seconds.", ex);
            }
        }
    }

    protected override async Task<InventoryDocument> LoadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(FilePath))
        {
            return new InventoryDocument();
        }

        await using var stream = File.OpenRead(FilePath);
        return await JsonSerializer.DeserializeAsync<InventoryDocument>(stream, SerializerOptions, cancellationToken).ConfigureAwait(false)
            ?? new InventoryDocument();
    }

    protected override async Task PersistAsync(InventoryDocument document, CancellationToken cancellationToken)
    {
        var tempPath = FilePath + ".tmp";
        await using (var stream = File.Create(tempPath))
        {
            await JsonSerializer.SerializeAsync(stream, document, SerializerOptions, cancellationToken).ConfigureAwait(false);
        }

        File.Move(tempPath, FilePath, overwrite: true);
    }
}
