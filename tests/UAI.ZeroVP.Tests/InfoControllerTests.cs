using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using UAI.ZeroVP.API.Controllers;
using UAI.ZeroVP.API.Instances;
using UAI.ZeroVP.API.Logging;
using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.Data.InMemory;
using UAI.ZeroVP.Data.Persistence;
using UAI.ZeroVP.DTO;

namespace UAI.ZeroVP.Tests;

public class InfoControllerTests
{
    private static async Task<InstanceInfoDto> GetInfoAsync(
        InMemoryTodoRepository repository,
        string environmentName,
        InstanceIdentity? instance = null,
        IServer? server = null,
        TodoStorageDescriptor? storage = null,
        TimeProvider? timeProvider = null,
        bool? exposeStorageLocation = true)
    {
        var effectiveTimeProvider = timeProvider ?? TimeProvider.System;
        var environment = new FakeHostEnvironment { EnvironmentName = environmentName };
        var controller = new InfoController(
            repository,
            environment,
            effectiveTimeProvider,
            instance ?? new InstanceIdentity("test-instance", new[] { "http://localhost:5258" }, effectiveTimeProvider),
            server ?? new FakeServer(),
            storage ?? new TodoStorageDescriptor(TodoStorageDescriptor.InMemory, Persistent: false, Shared: false, Location: null),
            BuildConfiguration(exposeStorageLocation));

        var result = await controller.Get(CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        return Assert.IsType<InstanceInfoDto>(ok.Value);
    }

    // null leaves the setting out, so the controller falls back to its environment-based default.
    private static IConfiguration BuildConfiguration(bool? exposeStorageLocation) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(exposeStorageLocation is { } expose
                ? new Dictionary<string, string?> { [InfoController.ExposeStorageLocationSetting] = expose ? "true" : "false" }
                : new Dictionary<string, string?>())
            .Build();

    private static InMemoryTodoRepository EmptyRepository() =>
        new(new InMemoryTodoOptions { SeedSampleData = false });

    [Fact]
    public async Task Get_ReturnsEnvironmentName()
    {
        var repository = EmptyRepository();

        var info = await GetInfoAsync(repository, "Staging");

        Assert.Equal("Staging", info.Environment);
    }

    [Fact]
    public async Task Get_ReturnsMachineName()
    {
        var repository = EmptyRepository();

        var info = await GetInfoAsync(repository, "Testing");

        Assert.Equal(System.Environment.MachineName, info.MachineName);
    }

    [Fact]
    public async Task Get_ReturnsUptimeFromInstanceStartupTimestampWithExactElapsedTicks()
    {
        var timeProvider = new FakeTimeProvider { Timestamp = 42 };
        var instance = new InstanceIdentity("test-instance", new[] { "http://localhost:5258" }, timeProvider);
        timeProvider.Timestamp += TimeSpan.FromTicks(123456).Ticks;

        var info = await GetInfoAsync(EmptyRepository(), "Testing", instance, timeProvider: timeProvider);

        Assert.Equal(123456, info.Uptime.Ticks);
    }

    [Fact]
    public async Task Get_ClampsNegativeUptimeToZero()
    {
        var timeProvider = new FakeTimeProvider { Timestamp = 100 };
        var instance = new InstanceIdentity("test-instance", new[] { "http://localhost:5258" }, timeProvider);
        timeProvider.Timestamp = 50;

        var info = await GetInfoAsync(EmptyRepository(), "Testing", instance, timeProvider: timeProvider);

        Assert.Equal(TimeSpan.Zero, info.Uptime);
        Assert.True(info.Uptime >= TimeSpan.Zero);
    }

    [Fact]
    public async Task Get_ReportsNumberOfTasksInMemory()
    {
        var repository = EmptyRepository();
        await repository.AddAsync(new TodoItem { Id = Guid.NewGuid(), Title = "A", CreatedAtUtc = DateTimeOffset.UtcNow });
        await repository.AddAsync(new TodoItem { Id = Guid.NewGuid(), Title = "B", CreatedAtUtc = DateTimeOffset.UtcNow });

        var info = await GetInfoAsync(repository, "Testing");

        Assert.Equal(2, info.TodoCount);
    }

    [Fact]
    public async Task Get_ReturnsInstanceId()
    {
        var instance = new InstanceIdentity("api-7", new[] { "http://localhost:5264" });

        var info = await GetInfoAsync(EmptyRepository(), "Testing", instance);

        Assert.Equal("api-7", info.InstanceId);
    }

    [Fact]
    public async Task Get_ReturnsActualListeningUrlsAndPort_WhenServerReportsThem()
    {
        // The server reports the real address (e.g. after binding port 0); it wins over the configured one.
        var instance = new InstanceIdentity("api-1", new[] { "http://localhost:0" });
        var server = new FakeServer("http://127.0.0.1:6123");

        var info = await GetInfoAsync(EmptyRepository(), "Testing", instance, server);

        Assert.Equal(new[] { "http://127.0.0.1:6123" }, info.Urls);
        Assert.Equal(6123, info.Port);
    }

    [Fact]
    public async Task Get_FallsBackToConfiguredUrls_WhenServerReportsNone()
    {
        var instance = new InstanceIdentity("api-2", new[] { "http://localhost:5301", "https://localhost:7301" });

        var info = await GetInfoAsync(EmptyRepository(), "Testing", instance, new FakeServer());

        Assert.Equal(new[] { "http://localhost:5301", "https://localhost:7301" }, info.Urls);
        Assert.Equal(5301, info.Port);
    }

    [Fact]
    public async Task Get_TwoInstances_ReportDifferentIdAndPort()
    {
        var first = await GetInfoAsync(
            EmptyRepository(), "Testing", new InstanceIdentity("api-1", new[] { "http://localhost:5258" }));
        var second = await GetInfoAsync(
            EmptyRepository(), "Testing", new InstanceIdentity("api-2", new[] { "http://localhost:5259" }));

        Assert.NotEqual(first.InstanceId, second.InstanceId);
        Assert.Equal(5258, first.Port);
        Assert.Equal(5259, second.Port);
    }

    [Fact]
    public async Task Get_ReportsSharedStorageWithLocation()
    {
        var storage = new TodoStorageDescriptor(TodoStorageDescriptor.SharedJsonFile, Persistent: true, Shared: true, "/data/todos.json");

        var info = await GetInfoAsync(EmptyRepository(), "Testing", storage: storage);

        Assert.NotNull(info.Storage);
        Assert.Equal("SharedJsonFile", info.Storage!.Type);
        Assert.True(info.Storage.Persistent);
        Assert.True(info.Storage.Shared);
        Assert.Equal("/data/todos.json", info.Storage.Location);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task Get_OutsideDevelopment_HidesStorageLocationByDefault(string environmentName)
    {
        var storage = new TodoStorageDescriptor(TodoStorageDescriptor.SharedJsonFile, Persistent: true, Shared: true, "/data/todos.json");

        var info = await GetInfoAsync(EmptyRepository(), environmentName, storage: storage, exposeStorageLocation: null);

        Assert.Equal("SharedJsonFile", info.Storage!.Type);
        Assert.True(info.Storage.Shared);
        Assert.Null(info.Storage.Location);
    }

    [Fact]
    public async Task Get_InDevelopment_ShowsStorageLocationByDefault()
    {
        var storage = new TodoStorageDescriptor(TodoStorageDescriptor.SharedJsonFile, Persistent: true, Shared: true, "/data/todos.json");

        var info = await GetInfoAsync(EmptyRepository(), "Development", storage: storage, exposeStorageLocation: null);

        Assert.Equal("/data/todos.json", info.Storage!.Location);
    }

    [Fact]
    public async Task Get_SettingOff_HidesStorageLocationEvenInDevelopment()
    {
        var storage = new TodoStorageDescriptor(TodoStorageDescriptor.JsonFile, Persistent: true, Shared: false, "/data/todos.json");

        var info = await GetInfoAsync(EmptyRepository(), "Development", storage: storage, exposeStorageLocation: false);

        Assert.Null(info.Storage!.Location);
    }

    [Fact]
    public async Task Get_ReportsInMemoryStorageWithoutLocation()
    {
        var info = await GetInfoAsync(EmptyRepository(), "Testing");

        Assert.Equal("InMemory", info.Storage!.Type);
        Assert.False(info.Storage.Persistent);
        Assert.False(info.Storage.Shared);
        Assert.Null(info.Storage.Location);
    }

    [Fact]
    public async Task Get_ReturnsInstanceInfoWithStructuralRecordEquality()
    {
        var info = await GetInfoAsync(EmptyRepository(), "Testing");
        var expected = new InstanceInfoDto
        {
            MachineName = info.MachineName,
            Environment = info.Environment,
            Version = info.Version,
            UtcNow = info.UtcNow,
            Uptime = info.Uptime,
            TodoCount = info.TodoCount,
            InstanceId = info.InstanceId,
            Urls = info.Urls,
            Port = info.Port,
            Storage = new StorageInfoDto
            {
                Type = info.Storage!.Type,
                Persistent = info.Storage.Persistent,
                Shared = info.Storage.Shared,
                Location = info.Storage.Location
            }
        };

        Assert.Equal(expected, info);
    }

    [Fact]
    public async Task DiRegistration_ResolvesSingletonsAndInitializesIdentityAtStartupEvenWhenFileLoggingIsDisabled()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder
                .DisableJsonPersistence()
                .ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["FileLogging:Enabled"] = "false"
                    })));

        using var client = factory.CreateClient();
        using var healthResponse = await client.GetAsync("/health");
        healthResponse.EnsureSuccessStatusCode();
        var afterStartup = TimeProvider.System.GetTimestamp();

        var concrete = factory.Services.GetRequiredService<InstanceIdentity>();
        var interfaceIdentity = factory.Services.GetRequiredService<IInstanceIdentity>();
        var lifecycleFirst = factory.Services.GetRequiredService<IApplicationLifecycleLogger>();
        var lifecycleSecond = factory.Services.GetRequiredService<IApplicationLifecycleLogger>();

        Assert.Same(concrete, interfaceIdentity);
        Assert.Same(lifecycleFirst, lifecycleSecond);
        Assert.True(
            concrete.StartupTimestamp <= afterStartup,
            "InstanceIdentity must be created at startup, not lazily on first resolution.");

        var info = await client.GetFromJsonAsync<InstanceInfoDto>("/api/info");
        Assert.NotNull(info);
        Assert.True(info.Uptime > TimeSpan.Zero);
    }

    /// <summary>Server that only reports the given addresses (like Kestrel after it has started).</summary>
    private sealed class FakeServer : IServer
    {
        public FakeServer(params string[] addresses)
        {
            var feature = new FakeAddressesFeature();

            foreach (var address in addresses)
            {
                feature.Addresses.Add(address);
            }

            var features = new FeatureCollection();
            features.Set<IServerAddressesFeature>(feature);
            Features = features;
        }

        public IFeatureCollection Features { get; }

        public Task StartAsync<TContext>(IHttpApplication<TContext> application, CancellationToken cancellationToken)
            where TContext : notnull => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public void Dispose()
        {
        }
    }

    private sealed class FakeAddressesFeature : IServerAddressesFeature
    {
        public ICollection<string> Addresses { get; } = new List<string>();

        public bool PreferHostingUrls { get; set; }
    }

    private sealed class FakeTimeProvider : TimeProvider
    {
        public long Timestamp { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Timestamp;
    }

    /// <summary>Nahrada za skutecne hostovaci prostredi aplikace.</summary>
    private sealed class FakeHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";
        public string ApplicationName { get; set; } = "UAI.ZeroVP.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
