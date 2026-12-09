using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using UAI.ZeroVP.API.Instances;

namespace UAI.ZeroVP.API.Logging;

/// <summary>
/// Logs application startup and shutdown events (event IDs 1000-1004).
/// <para>
/// <c>ApplicationStopping</c> and <c>ApplicationStopped</c> fire on Ctrl+C,
/// SIGTERM, and <c>docker stop</c>. On forceful termination (SIGKILL, process crash,
/// <c>docker kill</c>) nothing can be logged - the application has no opportunity to observe it.
/// </para>
/// </summary>
public sealed class ApplicationLifecycleLogger : IApplicationLifecycleLogger
{
    private readonly ILogger<ApplicationLifecycleLogger> _logger;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly IHostEnvironment _environment;
    private readonly IServer _server;

    /// <summary>Creates the service with dependencies from the DI container.</summary>
    public ApplicationLifecycleLogger(
        ILogger<ApplicationLifecycleLogger> logger,
        IHostApplicationLifetime lifetime,
        IHostEnvironment environment,
        IServer server)
    {
        _logger = logger;
        _lifetime = lifetime;
        _environment = environment;
        _server = server;
    }

    /// <summary>
    /// Logs the <c>ApplicationStarting</c> event and subscribes to the remaining lifecycle events.
    /// Program calls it once, just before starting the server; calling it again would register the
    /// handlers twice (this is not guarded).
    /// </summary>
    public void LogStarting()
    {
        _lifetime.ApplicationStarted.Register(OnStarted);
        _lifetime.ApplicationStopping.Register(OnStopping);
        _lifetime.ApplicationStopped.Register(OnStopped);

        _logger.LogInformation(LogEvents.ApplicationStarting,
            "Application is starting (environment {Environment}, version {Version}).",
            _environment.EnvironmentName, ApplicationVersion.Current);
    }

    /// <summary>Logs the <c>ApplicationFailed</c> event - startup or execution failed with an error.</summary>
    public void LogFailed(Exception exception) =>
        _logger.LogCritical(LogEvents.ApplicationFailed, exception, "Application terminated with an unexpected error.");

    private void OnStarted()
    {
        var addresses = _server.Features.Get<IServerAddressesFeature>()?.Addresses;
        if (addresses is null || addresses.Count == 0)
        {
            // For example the in-memory test server, which has no network address.
            _logger.LogInformation(LogEvents.ApplicationStarted, "Application started.");
            return;
        }

        _logger.LogInformation(LogEvents.ApplicationStarted,
            "Application started and is listening on {Urls}.", string.Join(", ", addresses));
    }

    private void OnStopping() =>
        _logger.LogInformation(LogEvents.ApplicationStopping, "Application is stopping.");

    private void OnStopped() =>
        _logger.LogInformation(LogEvents.ApplicationStopped, "Application stopped.");
}
