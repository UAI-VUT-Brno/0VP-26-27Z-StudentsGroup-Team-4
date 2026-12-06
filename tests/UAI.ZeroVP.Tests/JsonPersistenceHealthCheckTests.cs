using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using UAI.ZeroVP.API.HealthChecks;
using UAI.ZeroVP.Data.Persistence;
using UAI.ZeroVP.Tests.Logging;

namespace UAI.ZeroVP.Tests;

public sealed class JsonPersistenceHealthCheckTests
{
    [Fact]
    public async Task HealthEndpoint_WhenPersistenceDirectoryIsInaccessible_ReturnsUnhealthyWithoutPath()
    {
        using var tempDirectory = new TempDir();
        var blockingFile = Path.Combine(tempDirectory.FullPath, "not-a-directory");
        await File.WriteAllTextAsync(blockingFile, "block");
        var persistencePath = Path.Combine(blockingFile, "todos.json");

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["FileLogging:Enabled"] = "false",
                    ["JsonPersistence:Enabled"] = "true",
                    ["JsonPersistence:FilePath"] = persistencePath,
                    ["Todo:SeedSampleData"] = "false"
                })));

        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/health");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain(tempDirectory.FullPath, body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CheckHealthAsync_WhenPersistenceDirectoryIsWritable_ReturnsHealthyWithoutLeavingProbeFile()
    {
        using var tempDirectory = new TempDir();
        var persistencePath = Path.Combine(tempDirectory.FullPath, "nested", "todos.json");
        var check = new JsonPersistenceDirectoryHealthCheck(new JsonPersistenceOptions
        {
            Enabled = true,
            FilePath = persistencePath
        });

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Healthy, result.Status);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(persistencePath)!, "*.tmp"));
    }

    [Fact]
    public async Task CheckHealthAsync_WhenCancelled_ReturnsCancelledTask()
    {
        var check = new JsonPersistenceDirectoryHealthCheck(new JsonPersistenceOptions
        {
            Enabled = true,
            FilePath = Path.Combine(Path.GetTempPath(), "todos.json")
        });
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var task = check.CheckHealthAsync(new HealthCheckContext(), cts.Token);

        Assert.True(task.IsCanceled);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    [Fact]
    public async Task CheckHealthAsync_WhenPersistenceDirectoryIsInaccessible_ReturnsUnhealthyWithException()
    {
        using var tempDirectory = new TempDir();
        var blockingFile = Path.Combine(tempDirectory.FullPath, "not-a-directory");
        await File.WriteAllTextAsync(blockingFile, "block");
        var check = new JsonPersistenceDirectoryHealthCheck(new JsonPersistenceOptions
        {
            Enabled = true,
            FilePath = Path.Combine(blockingFile, "todos.json")
        });

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.IsAssignableFrom<IOException>(result.Exception);
    }
}
