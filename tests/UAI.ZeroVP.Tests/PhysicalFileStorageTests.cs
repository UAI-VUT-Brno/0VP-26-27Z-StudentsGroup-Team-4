using UAI.ZeroVP.Data.Persistence;

namespace UAI.ZeroVP.Tests;

/// <summary>
/// 0VP-T4-F12: <see cref="PhysicalFileStorage.WriteAllTextAsync"/> must replace the target file
/// atomically, so an interrupted or concurrent save never leaves a partially written file.
/// </summary>
public sealed class PhysicalFileStorageTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "zerovp-filestorage-" + Guid.NewGuid().ToString("N"));
    private readonly PhysicalFileStorage _storage = new();

    public PhysicalFileStorageTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string TodosPath => Path.Combine(_directory, "todos.json");

    private string[] OtherFiles() =>
        Directory.GetFiles(_directory).Where(file => file != TodosPath).Select(Path.GetFileName).ToArray()!;

    [Fact]
    public async Task WriteAllTextAsync_ReplacesTheFile_AndLeavesNoTemporaryFile()
    {
        await File.WriteAllTextAsync(TodosPath, "[\"a much longer original content that must disappear completely\"]");

        await _storage.WriteAllTextAsync(TodosPath, "[]");

        Assert.Equal("[]", await File.ReadAllTextAsync(TodosPath));
        Assert.Empty(OtherFiles());
    }

    [Fact]
    public async Task WriteAllTextAsync_CreatesMissingDirectory()
    {
        var path = Path.Combine(_directory, "nested", "data", "todos.json");

        await _storage.WriteAllTextAsync(path, "[1]");

        Assert.Equal("[1]", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task WriteAllTextAsync_RelativePath_ResolvesAgainstCurrentDirectory()
    {
        var path = $"zerovp-{Guid.NewGuid():N}.json";

        try
        {
            await _storage.WriteAllTextAsync(path, "[]");

            Assert.Equal("[]", await File.ReadAllTextAsync(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task WriteAllTextAsync_RootPath_ThrowsArgumentException()
    {
        var rootPath = Path.GetPathRoot(_directory)!;

        await Assert.ThrowsAsync<ArgumentException>(() => _storage.WriteAllTextAsync(rootPath, "[]"));
    }

    [Fact]
    public async Task WriteAllTextAsync_WhenTempCleanupThrowsUnauthorizedAccessException_CompletesSuccessfully()
    {
        var storage = new PhysicalFileStorage(_ => throw new UnauthorizedAccessException("Access denied."));

        await storage.WriteAllTextAsync(TodosPath, "[]");

        Assert.Equal("[]", await File.ReadAllTextAsync(TodosPath));
    }

    [Fact]
    public async Task OpenReadAsync_MissingFile_ThrowsFileNotFoundException()
    {
        await Assert.ThrowsAsync<FileNotFoundException>(() => _storage.OpenReadAsync(TodosPath));
    }

    [Fact]
    public async Task OpenReadAsync_WhenPreCancelled_ThrowsOperationCanceledException()
    {
        await File.WriteAllTextAsync(TodosPath, "[]");
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _storage.OpenReadAsync(TodosPath, cancelled.Token));
    }

    [Fact]
    public async Task CopyAsync_CopiesFileAndHonorsOverwrite()
    {
        var sourcePath = Path.Combine(_directory, "source.json");
        var destinationPath = Path.Combine(_directory, "destination.json");
        await File.WriteAllTextAsync(sourcePath, "source");

        await _storage.CopyAsync(sourcePath, destinationPath, overwrite: false);

        Assert.Equal("source", await File.ReadAllTextAsync(destinationPath));
        await File.WriteAllTextAsync(sourcePath, "updated");
        await Assert.ThrowsAsync<IOException>(
            () => _storage.CopyAsync(sourcePath, destinationPath, overwrite: false));
        await _storage.CopyAsync(sourcePath, destinationPath, overwrite: true);

        Assert.Equal("updated", await File.ReadAllTextAsync(destinationPath));
        Assert.Equal(2, Directory.GetFiles(_directory).Length);
    }

    [Fact]
    public async Task CopyAsync_RootDestinationPath_ThrowsArgumentException()
    {
        var sourcePath = Path.Combine(_directory, "source.json");
        await File.WriteAllTextAsync(sourcePath, "source");
        var rootPath = Path.GetPathRoot(_directory)!;

        await Assert.ThrowsAsync<ArgumentException>(
            () => _storage.CopyAsync(sourcePath, rootPath, overwrite: false));
    }

    [Fact]
    public async Task CopyAsync_WhenPreCancelled_ThrowsOperationCanceledExceptionAndLeavesNoFiles()
    {
        var sourcePath = Path.Combine(_directory, "source.json");
        var destinationPath = Path.Combine(_directory, "destination.json");
        await File.WriteAllTextAsync(sourcePath, "source");
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _storage.CopyAsync(sourcePath, destinationPath, overwrite: false, cancelled.Token));

        Assert.False(File.Exists(destinationPath));
        Assert.Equal("source.json", Path.GetFileName(Assert.Single(Directory.GetFiles(_directory))));
    }

    [Fact]
    public async Task CopyAsync_WhenCancelledDuringCopy_DeletesTemporaryFileAndLeavesNoDestination()
    {
        var sourcePath = Path.Combine(_directory, "source.json");
        var destinationPath = Path.Combine(_directory, "destination.json");
        await File.WriteAllTextAsync(sourcePath, "source");

        var copyStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var storage = new PhysicalFileStorage(
            File.Delete,
            async (_, _, cancellationToken) =>
            {
                copyStarted.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            });

        using var cancellationSource = new CancellationTokenSource();
        var copying = storage.CopyAsync(sourcePath, destinationPath, overwrite: false, cancellationSource.Token);

        await copyStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await cancellationSource.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => copying);

        Assert.False(File.Exists(destinationPath));
        Assert.Equal("source.json", Path.GetFileName(Assert.Single(Directory.GetFiles(_directory))));
    }

    [Fact]
    public async Task WriteAllTextAsync_WhenCancelled_KeepsTheOriginalAndLeavesNoTemporaryFile()
    {
        const string original = "[\"original\"]";
        await File.WriteAllTextAsync(TodosPath, original);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _storage.WriteAllTextAsync(TodosPath, new string('x', 1_000_000), cancelled.Token));

        Assert.Equal(original, await File.ReadAllTextAsync(TodosPath));
        Assert.Empty(OtherFiles());
    }

    [Fact]
    public async Task ConcurrentWrites_AlwaysLeaveOneCompleteVersion()
    {
        // Different lengths: a non-atomic in-place write would leave a mix of two versions
        // or the tail of a longer one behind a shorter one.
        var versions = Enumerable.Range(1, 40)
            .Select(i => "[" + string.Join(',', Enumerable.Repeat($"\"v{i}\"", i * 500)) + "]")
            .ToList();

        await Task.WhenAll(versions.Select(content => Task.Run(() => _storage.WriteAllTextAsync(TodosPath, content))));

        Assert.Contains(await File.ReadAllTextAsync(TodosPath), versions);
        Assert.Empty(OtherFiles());
    }
}
