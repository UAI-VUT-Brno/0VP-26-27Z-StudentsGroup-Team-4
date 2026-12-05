namespace UAI.ZeroVP.Data.Persistence;

/// <summary>
/// Abstraction for file system operations to decouple data persistence from the physical disk,
/// enabling deterministic unit testing of file I/O edge cases.
/// </summary>
public interface IFileStorage
{
    /// <summary>Asynchronously reads the entire file content into a string.</summary>
    Task<string> ReadAllTextAsync(string path, CancellationToken cancellationToken = default);

    /// <summary>Asynchronously opens a file for reading.</summary>
    async Task<Stream> OpenReadAsync(string path, CancellationToken cancellationToken = default)
    {
        var content = await ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        return new MemoryStream(System.Text.Encoding.UTF8.GetBytes(content), writable: false);
    }

    /// <summary>Asynchronously writes the specified string content to a file, creating target directories if needed.</summary>
    Task WriteAllTextAsync(string path, string content, CancellationToken cancellationToken = default);

    /// <summary>Asynchronously writes content, optionally requesting write-through storage.</summary>
    Task WriteAllTextAsync(
        string path,
        string content,
        bool flushToDisk,
        CancellationToken cancellationToken = default) =>
        WriteAllTextAsync(path, content, cancellationToken);

    /// <summary>Asynchronously copies an existing file to a new file.</summary>
    Task CopyAsync(
        string sourcePath,
        string destinationPath,
        bool overwrite,
        CancellationToken cancellationToken = default);
}
