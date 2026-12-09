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
/// A busy file lock (another instance or a queue of requests holds it) is <c>Degraded</c>, not <c>Unhealthy</c>:
/// the storage is not broken, the REST API answers <c>503</c> with <c>Retry-After</c> for the same reason, and
/// <c>Degraded</c> keeps <c>/health</c> at <c>200</c>, so Docker does not mark a replica unhealthy because of a
/// temporary wait.
/// </summary>
/// <remarks>
/// The descriptions never contain the file path (<c>/health</c> is public); the attached exception,
/// which the health check service writes to the log, has all details.
/// The check never waits longer than <see cref="DefaultMaxWait"/> for the lock, instead of up to
/// <c>LockTimeoutMilliseconds</c> (10 s by default), so it answers before the 4 s timeout of the
/// container health check tool (see <c>Dockerfile</c>) and the 5 s healthcheck timeout in <c>docker-compose.yml</c>.
/// </remarks>
public sealed class SharedStorageFileHealthCheck : IHealthCheck
{
    /// <summary>Longest time the check waits for the shared file lock (below the 4 s timeout of the container probe).</summary>
    internal static readonly TimeSpan DefaultMaxWait = TimeSpan.FromSeconds(3);

    private readonly ITodoRepository _repository;
    private readonly TimeSpan _maxWait;

    /// <summary>Creates the health check with the repository from the DI container.</summary>
    /// <param name="repository">The task repository; only <see cref="SharedJsonFileTodoRepository"/> is checked.</param>
    public SharedStorageFileHealthCheck(ITodoRepository repository)
        : this(repository, DefaultMaxWait)
    {
    }

    /// <summary>Creates the health check with its own limit for waiting on the file lock (used by tests).</summary>
    /// <param name="repository">The task repository; only <see cref="SharedJsonFileTodoRepository"/> is checked.</param>
    /// <param name="maxWait">Longest time to wait for the file lock before reporting <c>Degraded</c>.</param>
    internal SharedStorageFileHealthCheck(ITodoRepository repository, TimeSpan maxWait)
    {
        _repository = repository;
        _maxWait = maxWait;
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

        // Bounds the wait for the lock; cancellation requested by the caller is not swallowed (see below).
        using var waitLimit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        waitLimit.CancelAfter(_maxWait);

        try
        {
            await sharedRepository.VerifyFileAsync(waitLimit.Token).ConfigureAwait(false);

            return HealthCheckResult.Healthy("Shared task storage file is readable.");
        }
        catch (TodoStorageCorruptedException exception)
        {
            return HealthCheckResult.Unhealthy("Shared task storage file is corrupted.", exception);
        }
        catch (TimeoutException exception)
        {
            // TodoStorageLockTimeoutException: busy, not broken.
            return HealthCheckResult.Degraded("Shared task storage file is busy (locked by another instance or request).", exception);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Only the limit above fired, not the caller: the lock stayed busy for the whole limit.
            return HealthCheckResult.Degraded("Shared task storage file is busy (locked by another instance or request).", exception);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return HealthCheckResult.Unhealthy("Shared task storage file cannot be read.", exception);
        }
    }
}
