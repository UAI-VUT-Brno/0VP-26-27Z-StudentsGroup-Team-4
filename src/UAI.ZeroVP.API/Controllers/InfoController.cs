using System.Net.Mime;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Mvc;
using UAI.ZeroVP.API.Instances;
using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.Data.Persistence;
using UAI.ZeroVP.DTO;

namespace UAI.ZeroVP.API.Controllers;

/// <summary>
/// Diagnostic endpoint. Shows which instance (container or localhost process)
/// handled the request - its ID and address - and how many tasks it currently holds.
/// <para>
/// The full path of the storage file (<c>storage.location</c>) is shown only when
/// <see cref="ExposeStorageLocationSetting"/> is <c>true</c>; by default only in the Development
/// environment. Like <c>/health</c>, the endpoint has no authentication, and an absolute path reveals
/// the server's directory layout.
/// </para>
/// </summary>
[ApiController]
[Route("api/info")]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, MediaTypeNames.Application.ProblemJson)]
public sealed class InfoController : ControllerBase
{
    /// <summary>
    /// Configuration key that shows the storage file path in the response (<c>Info__ExposeStorageLocation</c>
    /// as an environment variable). Defaults to <c>true</c> in Development and <c>false</c> elsewhere.
    /// </summary>
    public const string ExposeStorageLocationSetting = "Info:ExposeStorageLocation";

    private readonly ITodoRepository _repository;
    private readonly IHostEnvironment _environment;
    private readonly TimeProvider _timeProvider;
    private readonly IInstanceIdentity _instance;
    private readonly IServer _server;
    private readonly TodoStorageDescriptor _storage;
    private readonly bool _exposeStorageLocation;

    /// <summary>Creates the controller with dependencies from the DI container.</summary>
    public InfoController(
        ITodoRepository repository,
        IHostEnvironment environment,
        TimeProvider timeProvider,
        IInstanceIdentity instance,
        IServer server,
        TodoStorageDescriptor storage,
        IConfiguration configuration)
    {
        _repository = repository;
        _environment = environment;
        _timeProvider = timeProvider;
        _instance = instance;
        _server = server;
        _storage = storage;
        _exposeStorageLocation = configuration.GetValue(ExposeStorageLocationSetting, environment.IsDevelopment());
    }

    /// <summary>Returns information about the running API instance.</summary>
    /// <response code="200">Instance details: ID, machine name, addresses and port, environment, version,
    /// current time, uptime, task count and storage backend (its file path only when
    /// <see cref="ExposeStorageLocationSetting"/> allows it).</response>
    [HttpGet]
    [ProducesResponseType(typeof(InstanceInfoDto), StatusCodes.Status200OK, MediaTypeNames.Application.Json)]
    public async Task<ActionResult<InstanceInfoDto>> Get(CancellationToken cancellationToken)
    {
        var urls = _instance.GetListeningUrls(_server);
        var utcNow = _timeProvider.GetUtcNow();
        // The system clock never goes backwards; the clamp only protects against a test clock that does.
        var uptime = _timeProvider.GetElapsedTime(_instance.StartupTimestamp);
        if (uptime < TimeSpan.Zero)
        {
            uptime = TimeSpan.Zero;
        }

        return Ok(new InstanceInfoDto
        {
            MachineName = Environment.MachineName,
            Environment = _environment.EnvironmentName,
            Version = ApplicationVersion.Current,
            UtcNow = utcNow,
            Uptime = uptime,
            TodoCount = await _repository.CountAsync(cancellationToken),
            InstanceId = _instance.Id,
            Urls = urls,
            Port = InstanceIdentity.TryGetPort(urls.FirstOrDefault()),
            Storage = new StorageInfoDto
            {
                Type = _storage.Type,
                Persistent = _storage.Persistent,
                Shared = _storage.Shared,
                Location = _exposeStorageLocation ? _storage.Location : null
            }
        });
    }
}
