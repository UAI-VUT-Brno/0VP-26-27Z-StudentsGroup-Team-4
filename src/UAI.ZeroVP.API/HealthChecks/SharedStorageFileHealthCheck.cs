using Microsoft.Extensions.Diagnostics.HealthChecks;
using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.Data.Persistence;

namespace UAI.ZeroVP.API.HealthChecks;

/// <summary>
/// Shared mode only: checks that the shared task file can be read and contains valid tasks.
/// The file is read on every request there, so a file damaged while the application runs makes the
/// REST API answer <c>503</c>; this check makes <c>/health</c> report the same state instead of
/// <c>Healthy</c>. A missing file is healthy; an empty one is corrupted. In the snapshot mode the tasks live in memory
/// and a corrupted file stops the startup, so there is nothing to check here.
/// </summary>
/// <remarks>
/// The descriptions never contain the file path (<c>/health</c> is public); the attached exception,
/// which the health check service writes to the log, has all details.
/// </remarks>
public sealed class SharedStorageFileHealthCheck : IHealthCheck
{
    private readonly ITodoRepository _repository;

    /// <summary>Creates the health check with the repository from the DI container.</summary>
    /// <param name="repository">The task repository; only <see cref="SharedJsonFileTodoRepository"/> is checked.</param>
    public SharedStorageFileHealthCheck(ITodoRepository repository)
    {
        _repository = repository;
    }

    /// <inheritdoc />
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (_repository is not SharedJsonFileTodoRepository sharedRepository)
        {
            return HealthCheckResult.Healthy("Shared task storage is not used.");
        }

        try
        {
            await sharedRepository.VerifyFileAsync(cancellationToken).ConfigureAwait(false);

            return HealthCheckResult.Healthy("Shared task storage file is readable.");
        }
        catch (TodoStorageCorruptedException exception)
        {
            return HealthCheckResult.Unhealthy("Shared task storage file is corrupted.", exception);
        }
        catch (TimeoutException exception)
        {
            return HealthCheckResult.Unhealthy("Shared task storage file is locked for too long.", exception);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return HealthCheckResult.Unhealthy("Shared task storage file cannot be read.", exception);
        }
    }
}
