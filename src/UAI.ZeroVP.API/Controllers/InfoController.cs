using System.Diagnostics;
using System.Reflection;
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
/// </summary>
[ApiController]
[Route("api/info")]
[Produces("application/json")]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
public sealed class InfoController : ControllerBase
{
    private readonly ITodoRepository _repository;
    private readonly IHostEnvironment _environment;
    private readonly TimeProvider _timeProvider;
    private readonly InstanceIdentity _instance;
    private readonly IServer _server;
    private readonly TodoStorageDescriptor _storage;

    /// <summary>Creates the controller with dependencies from the DI container.</summary>
    public InfoController(
        ITodoRepository repository,
        IHostEnvironment environment,
        TimeProvider timeProvider,
        InstanceIdentity instance,
        IServer server,
        TodoStorageDescriptor storage)
    {
        _repository = repository;
        _environment = environment;
        _timeProvider = timeProvider;
        _instance = instance;
        _server = server;
        _storage = storage;
    }

    /// <summary>Returns information about the running API instance.</summary>
    /// <response code="200">Instance details: ID, address and port, environment, uptime, task count.</response>
    [HttpGet]
    [ProducesResponseType(typeof(InstanceInfoDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<InstanceInfoDto>> Get(CancellationToken cancellationToken)
    {
        var version = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? "unknown";

        // Process is IDisposable. Without using, each /api/info request would retain
        // a native process handle until the next garbage collection.
        using var process = Process.GetCurrentProcess();

        var urls = _instance.GetListeningUrls(_server);

        return Ok(new InstanceInfoDto
        {
            MachineName = Environment.MachineName,
            Environment = _environment.EnvironmentName,
            Version = version,
            UtcNow = _timeProvider.GetUtcNow(),
            Uptime = _timeProvider.GetUtcNow() - process.StartTime.ToUniversalTime(),
            TodoCount = await _repository.CountAsync(cancellationToken),
            InstanceId = _instance.Id,
            Urls = urls,
            Port = InstanceIdentity.TryGetPort(urls.FirstOrDefault()),
            Storage = new StorageInfoDto
            {
                Type = _storage.Type,
                Persistent = _storage.Persistent,
                Shared = _storage.Shared,
                Location = _storage.Location
            }
        });
    }
}
