using Microsoft.Extensions.Diagnostics.HealthChecks;
using UAI.ZeroVP.API.HealthChecks;
using UAI.ZeroVP.Data.InMemory;
using UAI.ZeroVP.Data.Persistence;
using UAI.ZeroVP.Tests.Logging;

namespace UAI.ZeroVP.Tests;

public sealed class SharedStorageFileHealthCheckTests : IDisposable
{
    private readonly TempDir _temp = new();

    private string DataFile => Path.Combine(_temp.FullPath, "shared", "todos.json");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task CheckHealthAsync_WhenRepositoryIsNotShared_ReturnsHealthy()
    {
        var check = new SharedStorageFileHealthCheck(new InMemoryTodoRepository());

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Fact]
    public async Task CheckHealthAsync_WhenSharedFileDoesNotExist_ReturnsHealthyAndCreatesNoFile()
    {
        using var repository = CreateSharedRepository();
        var check = new SharedStorageFileHealthCheck(repository);

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Healthy, result.Status);
        Assert.False(File.Exists(DataFile));
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    public async Task CheckHealthAsync_WhenSharedFileIsEmpty_ReturnsHealthy(string content)
    {
        WriteDataFile(content);
        using var repository = CreateSharedRepository();
        var check = new SharedStorageFileHealthCheck(repository);

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Theory]
    [InlineData("<<<not json>>>")]
    [InlineData("null")]
    [InlineData("[{\"Id\":\"00000000-0000-0000-0000-000000000000\",\"Title\":\"x\",\"CreatedAtUtc\":\"2026-12-01T10:00:00Z\"}]")]
    public async Task CheckHealthAsync_WhenSharedFileIsCorrupted_ReturnsUnhealthyWithoutPathAndLeavesFileUnchanged(string content)
    {
        WriteDataFile(content);
        using var repository = CreateSharedRepository();
        var check = new SharedStorageFileHealthCheck(repository);

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.IsType<TodoStorageCorruptedException>(result.Exception);
        Assert.DoesNotContain(_temp.FullPath, result.Description, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(content, File.ReadAllText(DataFile));
    }

    [Fact]
    public async Task CheckHealthAsync_WhenCancelled_ReturnsCancelledTask()
    {
        using var repository = CreateSharedRepository();
        var check = new SharedStorageFileHealthCheck(repository);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var task = check.CheckHealthAsync(new HealthCheckContext(), cts.Token);

        Assert.True(task.IsCanceled);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    private SharedJsonFileTodoRepository CreateSharedRepository() =>
        new(new JsonPersistenceOptions { Enabled = true, Shared = true, FilePath = DataFile });

    private void WriteDataFile(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DataFile)!);
        File.WriteAllText(DataFile, content);
    }
}
