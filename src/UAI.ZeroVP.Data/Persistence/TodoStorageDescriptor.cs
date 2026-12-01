namespace UAI.ZeroVP.Data.Persistence;

/// <summary>
/// Description of the storage backend currently used by an instance. Contains no secrets
/// (only the file path, no passwords or connection strings); exposed by <c>GET /api/info</c>.
/// </summary>
/// <param name="Type">Storage type: <see cref="InMemory"/>, <see cref="JsonFile"/>, or <see cref="SharedJsonFile"/>.</param>
/// <param name="Persistent">Whether data survives a process restart.</param>
/// <param name="Shared">Whether the storage is shared across multiple instances concurrently.</param>
/// <param name="Location">Full path to the file, or <c>null</c> for in-memory-only storage.</param>
public sealed record TodoStorageDescriptor(string Type, bool Persistent, bool Shared, string? Location)
{
    /// <summary>Process memory only.</summary>
    public const string InMemory = "InMemory";

    /// <summary>JSON file loaded on startup and saved on shutdown (single instance).</summary>
    public const string JsonFile = "JsonFile";

    /// <summary>JSON file shared by multiple instances; every change is persisted immediately.</summary>
    public const string SharedJsonFile = "SharedJsonFile";

    /// <summary>Derives the descriptor from persistence options.</summary>
    public static TodoStorageDescriptor From(JsonPersistenceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!options.Enabled)
        {
            return new TodoStorageDescriptor(InMemory, Persistent: false, Shared: false, Location: null);
        }

        var location = Path.GetFullPath(options.FilePath);

        return options.Shared
            ? new TodoStorageDescriptor(SharedJsonFile, Persistent: true, Shared: true, location)
            : new TodoStorageDescriptor(JsonFile, Persistent: true, Shared: false, location);
    }
}
