namespace UAI.ZeroVP.DTO;

/// <summary>
/// Storage backend used by an API instance. Contains no secrets - only the storage type and file path.
/// Two instances with the same <see cref="Location"/> and <see cref="Shared"/> = <c>true</c> share data.
/// </summary>
public sealed record StorageInfoDto
{
    /// <summary>Storage type: <c>InMemory</c>, <c>JsonFile</c> (single instance), or <c>SharedJsonFile</c> (multiple instances).</summary>
    public required string Type { get; init; }

    /// <summary>Whether data survives a process restart.</summary>
    public required bool Persistent { get; init; }

    /// <summary>Whether the storage is shared across multiple concurrent instances.</summary>
    public required bool Shared { get; init; }

    /// <summary>
    /// Full path to the data file; <c>null</c> for in-memory-only storage, and also when the server hides it
    /// (setting <c>Info:ExposeStorageLocation</c>, off by default outside the Development environment).
    /// </summary>
    public string? Location { get; init; }
}
