using System.IO;
using System.Text;

namespace UAI.ZeroVP.Data.Persistence;

/// <summary>
/// Default implementation of <see cref="IFileStorage"/> performing physical disk I/O.
/// </summary>
public sealed class PhysicalFileStorage : IFileStorage
{
    private const int MoveAttempts = 5;

    private static readonly UTF8Encoding Utf8WithoutBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Action<string> _deleteFile;
    private readonly Func<Stream, Stream, CancellationToken, Task> _copyStreamsAsync;

    /// <summary>Creates the default physical file storage.</summary>
    public PhysicalFileStorage()
        : this(File.Delete)
    {
    }

    // Test seam for unit tests; DI resolves the public parameterless constructor.
    internal PhysicalFileStorage(
        Action<string> deleteFile,
        Func<Stream, Stream, CancellationToken, Task>? copyStreamsAsync = null)
    {
        _deleteFile = deleteFile ?? throw new ArgumentNullException(nameof(deleteFile));
        _copyStreamsAsync = copyStreamsAsync ?? CopyStreamCoreAsync;
    }

    /// <inheritdoc />
    public Task<string> ReadAllTextAsync(string path, CancellationToken cancellationToken = default) =>
        File.ReadAllTextAsync(path, cancellationToken);

    /// <inheritdoc />
    public Task<Stream> OpenReadAsync(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        Stream stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 4096,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        return Task.FromResult(stream);
    }

    /// <summary>
    /// Atomically replaces <paramref name="path"/> with <paramref name="content"/> (UTF-8 without BOM).
    /// <para>
    /// The content is written to a unique temporary file in the same directory and moved over the target with
    /// <see cref="File.Move(string, string, bool)"/>: concurrent writers do not clobber each other (last move wins),
    /// readers and crash recovery see either the complete old file or the complete new file, and any failed or
    /// cancelled write leaves the target untouched and removes its temporary file in <c>finally</c>.
    /// </para>
    /// <para>
    /// The stream uses <see cref="FileOptions.Asynchronous"/> and, when requested, <see cref="FileOptions.WriteThrough"/>
    /// (<c>FILE_FLAG_WRITE_THROUGH</c> on Windows, <c>O_SYNC</c> on Unix) so disk writes do not require a separate
    /// blocking flush call. On Unix, .NET still emulates async file I/O on the thread pool, and write-through per
    /// write has different device-cache guarantees than an explicit <c>fsync</c>/<c>FlushFileBuffers</c>.
    /// </para>
    /// </summary>
    public Task WriteAllTextAsync(string path, string content, CancellationToken cancellationToken = default) =>
        WriteAllTextAsync(path, content, flushToDisk: true, cancellationToken);

    /// <inheritdoc />
    public async Task WriteAllTextAsync(
        string path,
        string content,
        bool flushToDisk,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var (fullPath, temporaryPath) = PrepareTemporaryFilePath(path, nameof(path));

        try
        {
            var stream = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                FileOptions.Asynchronous | (flushToDisk ? FileOptions.WriteThrough : FileOptions.None));
            await using (stream.ConfigureAwait(false))
            {
                var writer = new StreamWriter(stream, Utf8WithoutBom);
                await using (writer.ConfigureAwait(false))
                {
                    await writer.WriteAsync(content.AsMemory(), cancellationToken).ConfigureAwait(false);
                    await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    File.Move(temporaryPath, fullPath, overwrite: true);
                    break;
                }
                catch (Exception exception) when (attempt < MoveAttempts && (exception is IOException or UnauthorizedAccessException))
                {
                    // An antivirus or indexer can hold the target for a moment (mainly on Windows).
                    await Task.Delay(20 * attempt, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            TryDeleteTemporaryFile(temporaryPath);
        }
    }

    /// <summary>
    /// Asynchronously copies an existing file to a new file via an atomic temporary-file move.
    /// Intended for best-effort corruption backups, so it uses <see cref="FileOptions.Asynchronous"/>
    /// without <see cref="FileOptions.WriteThrough"/> or an explicit flush to disk.
    /// </summary>
    public async Task CopyAsync(
        string sourcePath,
        string destinationPath,
        bool overwrite,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var (fullDestinationPath, temporaryPath) = PrepareTemporaryFilePath(destinationPath, nameof(destinationPath));

        try
        {
            var source = new FileStream(
                sourcePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 4096,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            await using (source.ConfigureAwait(false))
            {
                var destination = new FileStream(
                    temporaryPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 4096,
                    FileOptions.Asynchronous);
                await using (destination.ConfigureAwait(false))
                {
                    await _copyStreamsAsync(source, destination, cancellationToken).ConfigureAwait(false);
                }
            }

            File.Move(temporaryPath, fullDestinationPath, overwrite);
        }
        finally
        {
            TryDeleteTemporaryFile(temporaryPath);
        }
    }

    private static Task CopyStreamCoreAsync(Stream source, Stream destination, CancellationToken cancellationToken) =>
        source.CopyToAsync(destination, 81920, cancellationToken);

    private static (string FullPath, string TemporaryPath) PrepareTemporaryFilePath(string path, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path, paramName);

        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        var fileName = Path.GetFileName(fullPath);

        if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(fileName))
        {
            throw new ArgumentException($"Path '{path}' must specify a file name and parent directory.", paramName);
        }

        Directory.CreateDirectory(directory);

        // Same directory as the target: a move within one file system is atomic.
        var temporaryPath = Path.Combine(directory, $".{fileName}.{Guid.NewGuid():N}.tmp");
        return (fullPath, temporaryPath);
    }

    private void TryDeleteTemporaryFile(string temporaryPath)
    {
        try
        {
            _deleteFile(temporaryPath);
        }
        catch (IOException)
        {
            // Best effort: a leftover temporary file never replaces the real data.
        }
        catch (UnauthorizedAccessException)
        {
            // Best effort: a leftover temporary file never replaces the real data.
        }
    }
}
