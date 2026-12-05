using UAI.ZeroVP.Data.InMemory;
using UAI.ZeroVP.Data.Persistence;

namespace UAI.ZeroVP.Tests;

public sealed class InMemoryTodoRepositoryPersistenceTests
{
    [Fact]
    public async Task LoadAsync_WithCorruptedJson_AwaitsAsynchronousBackupCopy()
    {
        const string path = "todos.json";
        const string corruptedJson = "{ invalid";
        var storage = new AsyncBackupFileStorage(path, corruptedJson);
        storage.CopyDelay = TimeSpan.FromMilliseconds(50);
        var repository = CreateRepository(storage, path);

        await repository.LoadAsync();

        Assert.True(storage.CopyCompleted);
        var backup = Assert.Single(storage.Files, file => file.Key.StartsWith($"{path}.corrupt-", StringComparison.Ordinal));
        Assert.Equal(corruptedJson, backup.Value);
    }

    [Fact]
    public async Task LoadAsync_WhenBackupCopyIsCancelled_PropagatesCancellation()
    {
        const string path = "todos.json";
        var storage = new AsyncBackupFileStorage(path, "{ invalid");
        storage.WaitForCopyCancellation = true;
        var repository = CreateRepository(storage, path);
        using var cancellationSource = new CancellationTokenSource();

        var loading = repository.LoadAsync(cancellationSource.Token);
        await storage.CopyStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await cancellationSource.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => loading);
    }

    private static InMemoryTodoRepository CreateRepository(AsyncBackupFileStorage storage, string path) =>
        new(
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System,
            storage,
            new JsonPersistenceOptions { Enabled = true, FilePath = path });

    private sealed class AsyncBackupFileStorage(string path, string content) : IFileStorage
    {
        public Dictionary<string, string> Files { get; } = new() { [path] = content };

        public TaskCompletionSource CopyStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TimeSpan CopyDelay { get; set; }

        public bool WaitForCopyCancellation { get; set; }

        public bool CopyCompleted { get; private set; }

        public Task<string> ReadAllTextAsync(string filePath, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Files[filePath]);
        }

        public Task WriteAllTextAsync(string filePath, string fileContent, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Files[filePath] = fileContent;
            return Task.CompletedTask;
        }

        public async Task CopyAsync(
            string sourcePath,
            string destinationPath,
            bool overwrite,
            CancellationToken cancellationToken = default)
        {
            CopyStarted.TrySetResult();

            if (WaitForCopyCancellation)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            else if (CopyDelay > TimeSpan.Zero)
            {
                await Task.Delay(CopyDelay, cancellationToken);
            }

            if (!overwrite && Files.ContainsKey(destinationPath))
            {
                throw new IOException("Destination already exists.");
            }

            Files[destinationPath] = Files[sourcePath];
            CopyCompleted = true;
        }
    }
}
