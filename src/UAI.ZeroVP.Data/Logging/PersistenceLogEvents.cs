using Microsoft.Extensions.Logging;

namespace UAI.ZeroVP.Data.Logging;

/// <summary>
/// Event identifiers for task persistence (range 4xxx). They live in the data layer because the
/// repositories write them; the API layer (hosted service) uses them as well. The other ranges are
/// in <c>UAI.ZeroVP.API.Logging.LogEvents</c>. Numbers are part of the documentation
/// (docs/logging.md), so do not change existing ones - add new events with a new ID.
/// </summary>
public static class PersistenceLogEvents
{
    /// <summary>Tasks are being loaded from storage on startup.</summary>
    public static readonly EventId StorageLoading = new(4000, nameof(StorageLoading));

    /// <summary>Tasks were loaded from the storage file (includes the task count).</summary>
    public static readonly EventId StorageLoaded = new(4001, nameof(StorageLoaded));

    /// <summary>The storage file does not exist yet; starting with sample data or with no tasks.</summary>
    public static readonly EventId StorageFileMissing = new(4002, nameof(StorageFileMissing));

    /// <summary>The storage file is empty or contains only whitespace; starting with no tasks.</summary>
    public static readonly EventId StorageFileEmpty = new(4003, nameof(StorageFileEmpty));

    /// <summary>The storage file contains <c>null</c> entries that were skipped.</summary>
    public static readonly EventId StorageNullEntriesSkipped = new(4004, nameof(StorageNullEntriesSkipped));

    /// <summary>The shutdown save is starting.</summary>
    public static readonly EventId StorageSaving = new(4005, nameof(StorageSaving));

    /// <summary>Tasks were saved to the storage file (includes the task count).</summary>
    public static readonly EventId StorageSaved = new(4006, nameof(StorageSaved));

    /// <summary>Saving tasks failed; changes made since startup are lost.</summary>
    public static readonly EventId StorageSaveFailed = new(4007, nameof(StorageSaveFailed));

    /// <summary>The shutdown save did not finish within its timeout.</summary>
    public static readonly EventId StorageSaveTimedOut = new(4008, nameof(StorageSaveTimedOut));

    /// <summary>
    /// A request failed because the shared storage file is corrupted (the REST API answered 503 or an MCP tool returned an error).
    /// A corrupted file found on startup stops the application instead (logged as <c>ApplicationFailed</c>, 1004).
    /// </summary>
    public static readonly EventId StorageCorrupted = new(4009, nameof(StorageCorrupted));

    /// <summary>
    /// A request failed because the shared storage file lock (another instance, or the queue in this one) stayed busy longer than the lock
    /// timeout (the REST API answered 503 or an MCP tool returned an error). Retrying can succeed.
    /// </summary>
    public static readonly EventId StorageLockTimedOut = new(4010, nameof(StorageLockTimedOut));
}
