using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using UAI.ZeroVP.API.Logging;
using UAI.ZeroVP.Data.DependencyInjection;
using UAI.ZeroVP.Data.InMemory;
using UAI.ZeroVP.Data.Persistence;
using UAI.ZeroVP.Tests.Logging;

namespace UAI.ZeroVP.Tests;

public sealed class OptionsValidationStartupTests
{
    [Theory]
    [InlineData("FileLogging:QueueCapacity", "0")]
    [InlineData("FileLogging:QueueCapacity", "-1")]
    [InlineData("FileLogging:RetainedFileCount", "-1")]
    public async Task InvalidNumericOption_ThrowsOptionsValidationExceptionAtStartup(string key, string value)
    {
        await AssertStartupValidationFailsAsync(new Dictionary<string, string?>
        {
            [key] = value
        });
    }

    [Theory]
    [InlineData("FileLogging:RetainedFileCount", "0")]
    [InlineData("FileLogging:QueueCapacity", "1")]
    public async Task ValidBoundaryNumericOption_StartsSuccessfully(string key, string value)
    {
        await using var app = BuildApp(new Dictionary<string, string?>
        {
            [key] = value
        });
        await app.StartAsync();
        await app.StopAsync();
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    public async Task SharedMode_InvalidLockTimeout_ThrowsOptionsValidationExceptionAtStartup(string value)
    {
        await AssertStartupValidationFailsAsync(SharedModeSettings(value));
    }

    [Fact]
    public async Task SharedMode_LockTimeoutOfOne_StartsSuccessfully()
    {
        await using var app = BuildApp(SharedModeSettings("1"));
        await app.StartAsync();
        await app.StopAsync();
    }

    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    public async Task SnapshotOrDisabledMode_IgnoresTheLockTimeout(string persistenceEnabled)
    {
        // Only the shared mode takes the file lock, so an unused setting must not stop the application.
        await using var app = BuildApp(new Dictionary<string, string?>
        {
            ["JsonPersistence:Enabled"] = persistenceEnabled,
            ["JsonPersistence:Shared"] = "false",
            ["JsonPersistence:LockTimeoutMilliseconds"] = "0"
        });
        await app.StartAsync();
        await app.StopAsync();
    }

    [Theory]
    [InlineData("FileLogging:Directory", "FileLogging:Enabled")]
    [InlineData("FileLogging:FileNamePrefix", "FileLogging:Enabled")]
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
    public async Task NullRequestLoggingExcludedPaths_ThrowsOptionsValidationExceptionAtStartup()
    {
        await AssertStartupValidationFailsAsync(
            new Dictionary<string, string?>(),
            services => services.Configure<RequestLoggingOptions>(options => options.ExcludedPaths = null!));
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

    [Fact]
    public async Task ProgramStartup_WithDefaultDevelopmentConfiguration_PassesOptionsValidation()
    {
        using var tempDirectory = new TempDir();

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder
                .RedirectLogsTo(Path.Combine(tempDirectory.FullPath, "logs"))
                .ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["JsonPersistence:FilePath"] = Path.Combine(tempDirectory.FullPath, "todos.json")
                    })));

        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/health");

        response.EnsureSuccessStatusCode();
    }

    // BuildApp registers no hosted service and nothing resolves the repository, so the file is never touched.
    private static Dictionary<string, string?> SharedModeSettings(string lockTimeoutMilliseconds) => new()
    {
        ["JsonPersistence:Enabled"] = "true",
        ["JsonPersistence:Shared"] = "true",
        ["JsonPersistence:LockTimeoutMilliseconds"] = lockTimeoutMilliseconds
    };

    private static Task AssertStartupValidationFailsAsync(
        Dictionary<string, string?> settings,
        Action<IServiceCollection>? configureServices = null) =>
        Assert.ThrowsAsync<OptionsValidationException>(async () =>
        {
            await using var app = BuildApp(settings, configureServices);
            await app.StartAsync();
        });

    private static WebApplication BuildApp(
        Dictionary<string, string?> settings,
        Action<IServiceCollection>? configureServices = null)
    {
        var effectiveSettings = new Dictionary<string, string?>
        {
            // Keep file logging and persistence disabled by default so tests do not write logs/ or data/ under bin/.
            ["FileLogging:Enabled"] = "false",
            ["JsonPersistence:Enabled"] = "false"
        };
        foreach (var pair in settings)
        {
            effectiveSettings[pair.Key] = pair.Value;
        }

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(effectiveSettings);
        builder.Services.AddTodoData(
            configureTodo: options => builder.Configuration
                .GetSection(InMemoryTodoOptions.SectionName)
                .Bind(options),
            configurePersistence: options => builder.Configuration
                .GetSection(JsonPersistenceOptions.SectionName)
                .Bind(options));
        // AddApplicationLogging resolves IOptions<FileLoggingOptions>.Value inside builder.Build() when
        // constructing its ILoggerProvider, whereas JsonPersistenceOptions and RequestLoggingOptions
        // are validated during app.StartAsync() via ValidateOnStart(). Both execute inside the
        // AssertStartupValidationFailsAsync lambda above.
        builder.AddApplicationLogging();
        configureServices?.Invoke(builder.Services);

        return builder.Build();
    }
}
