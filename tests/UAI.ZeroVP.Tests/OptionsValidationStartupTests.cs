using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using UAI.ZeroVP.API.Logging;
using UAI.ZeroVP.Data.DependencyInjection;
using UAI.ZeroVP.Data.InMemory;
using UAI.ZeroVP.Data.Persistence;

namespace UAI.ZeroVP.Tests;

public sealed class OptionsValidationStartupTests
{
    [Fact]
    public async Task InvalidLockTimeout_ThrowsOptionsValidationExceptionAtStartup()
    {
        await AssertStartupValidationFailsAsync(new Dictionary<string, string?>
        {
            ["JsonPersistence:LockTimeoutMilliseconds"] = "0"
        });
    }

    [Fact]
    public async Task InvalidQueueCapacity_ThrowsOptionsValidationExceptionAtStartup()
    {
        await AssertStartupValidationFailsAsync(new Dictionary<string, string?>
        {
            ["FileLogging:QueueCapacity"] = "0"
        });
    }

    [Fact]
    public async Task InvalidRetentionCount_ThrowsOptionsValidationExceptionAtStartup()
    {
        await AssertStartupValidationFailsAsync(new Dictionary<string, string?>
        {
            ["FileLogging:RetainedFileCount"] = "-1"
        });
    }

    [Theory]
    [InlineData("FileLogging:Directory", "FileLogging:Enabled")]
    [InlineData("JsonPersistence:FilePath", "JsonPersistence:Enabled")]
    public async Task EnabledFileOptionWithBlankPath_ThrowsOptionsValidationExceptionAtStartup(
        string pathKey,
        string enabledKey)
    {
        await AssertStartupValidationFailsAsync(new Dictionary<string, string?>
        {
            [pathKey] = " ",
            [enabledKey] = "true"
        });
    }

    [Fact]
    public async Task DisabledFileOptions_AcceptBlankPathsAtStartup()
    {
        var app = BuildApp(new Dictionary<string, string?>
        {
            ["FileLogging:Directory"] = "",
            ["FileLogging:Enabled"] = "false",
            ["JsonPersistence:FilePath"] = "",
            ["JsonPersistence:Enabled"] = "false"
        });
        await using (app)
        {
            await app.StartAsync();
            await app.StopAsync();
        }
    }

    private static Task AssertStartupValidationFailsAsync(Dictionary<string, string?> settings) =>
        Assert.ThrowsAsync<OptionsValidationException>(async () =>
        {
            await using var app = BuildApp(settings);
            await app.StartAsync();
        });

    private static WebApplication BuildApp(Dictionary<string, string?> settings)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddInMemoryTodoData(
            configureTodo: options => builder.Configuration
                .GetSection(InMemoryTodoOptions.SectionName)
                .Bind(options),
            configurePersistence: options => builder.Configuration
                .GetSection(JsonPersistenceOptions.SectionName)
                .Bind(options));
        builder.AddApplicationLogging();

        return builder.Build();
    }
}
