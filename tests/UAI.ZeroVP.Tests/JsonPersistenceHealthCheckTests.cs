using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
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
}
