using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.Data.Logging;
using UAI.ZeroVP.Data.Persistence;

namespace UAI.ZeroVP.API.HostedServices;

/// <summary>
/// Hosted service that loads the task repository on application startup and saves it before
/// process termination.
/// <para>
/// Startup: <see cref="ITodoRepository.LoadAsync"/> runs before the server accepts requests. If the
/// storage file is corrupted (<see cref="TodoStorageCorruptedException"/>) or cannot be read, the
/// exception stops the startup, so the application never runs on top of data it could not load and
/// the file is never overwritten: if <see cref="StopAsync"/> is still called after the failed start
/// (for example when a test host is disposed), the final save is skipped.
/// </para>
/// <para>
/// Shutdown performs a single final save in <see cref="StopAsync"/> after the server has drained
/// in-flight requests, bounded by an independent persistence timeout (5 seconds by default, shorter
/// than a typical 10-second container stop grace period; configure <c>stop_grace_period</c> in
/// Compose if shutdown steps need more time) so an expired host shutdown token does not abort
/// saving. The save is skipped when persistence is disabled or handled immediately per
/// write (<c>SharedJsonFile</c>).
/// </para>
/// </summary>
public sealed class TodoPersistenceHostedService : IHostedService
{
    private static readonly TimeSpan DefaultShutdownPersistenceTimeout = TimeSpan.FromSeconds(5);

    private readonly ITodoRepository _repository;
    private readonly ILogger<TodoPersistenceHostedService> _logger;
    private readonly TodoStorageDescriptor? _storageDescriptor;
    private readonly TimeSpan _shutdownPersistenceTimeout;
    private volatile bool _loadFailed;

    /// <summary>
    /// Initializes a new instance of the <see cref="TodoPersistenceHostedService"/> class.
    /// </summary>
    /// <param name="repository">The task repository.</param>
    /// <param name="logger">The logger instance.</param>
    /// <param name="storageDescriptor">Optional storage descriptor used to skip redundant work and messages.</param>
    /// <param name="shutdownPersistenceTimeout">Optional bounded timeout for the final shutdown save; defaults to 5 seconds.</param>
    public TodoPersistenceHostedService(
        ITodoRepository repository,
        ILogger<TodoPersistenceHostedService> logger,
        TodoStorageDescriptor? storageDescriptor = null,
        TimeSpan? shutdownPersistenceTimeout = null)
    {
        if (shutdownPersistenceTimeout is { } customTimeout)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(customTimeout, TimeSpan.Zero);
            _shutdownPersistenceTimeout = customTimeout;
        }
        else
        {
            _shutdownPersistenceTimeout = DefaultShutdownPersistenceTimeout;
        }

        _repository = repository;
        _logger = logger;
        _storageDescriptor = storageDescriptor;
    }

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_storageDescriptor is not { Persistent: false })
        {
            _logger.LogInformation(PersistenceLogEvents.StorageLoading, "Loading tasks from persistent storage...");
        }

        try
        {
            await _repository.LoadAsync(cancellationToken);
        }
        catch
        {
            // Saving now would replace the file with whatever is in memory (nothing).
            _loadFailed = true;
            throw;
        }
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_loadFailed || _storageDescriptor is { Persistent: false } or { Shared: true })
        {
            return;
        }

        // StopAsync runs after the server has drained in-flight requests. Use an independent
        // bounded timeout rather than the already-expiring host token so the final save can
        // complete or fail cleanly without hanging indefinitely.
        _logger.LogInformation(PersistenceLogEvents.StorageSaving, "Application host is stopping. Saving tasks to persistent storage...");
        using var persistenceCts = new CancellationTokenSource(_shutdownPersistenceTimeout);
        await SaveSafeAsync(_shutdownPersistenceTimeout, persistenceCts.Token);
    }

    private async Task SaveSafeAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        try
        {
            await _repository.SaveAsync(cancellationToken);
        }
        catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(
                PersistenceLogEvents.StorageSaveTimedOut,
                exception,
                "Final task persistence timed out after {TimeoutSeconds:0.###} s during application shutdown; unsaved changes may be lost.",
                timeout.TotalSeconds);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(
                PersistenceLogEvents.StorageSaveFailed,
                exception,
                "Saving tasks during application shutdown failed; changes made since startup are lost.");
        }
    }
}
