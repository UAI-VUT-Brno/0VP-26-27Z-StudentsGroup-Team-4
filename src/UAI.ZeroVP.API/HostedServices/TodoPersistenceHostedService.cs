using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.Data.Persistence;

namespace UAI.ZeroVP.API.HostedServices;

/// <summary>
/// Hosted service that hooks into application startup and shutdown lifecycles
/// to initialize the task repository from file and save tasks before process termination.
/// <para>
/// Shutdown performs a single final flush in <see cref="StopAsync"/> after the server has drained
/// in-flight requests, bounded by an independent persistence timeout so an expired host shutdown
/// token does not abort saving. Shutdown flushing is skipped when persistence is disabled or
/// handled immediately per write (<c>SharedJsonFile</c>).
/// </para>
/// </summary>
public sealed class TodoPersistenceHostedService : IHostedLifecycleService
{
    private static readonly TimeSpan ShutdownPersistenceTimeout = TimeSpan.FromSeconds(10);

    private readonly ITodoRepository _repository;
    private readonly ILogger<TodoPersistenceHostedService> _logger;
    private readonly TodoStorageDescriptor? _storageDescriptor;

    /// <summary>
    /// Initializes a new instance of the <see cref="TodoPersistenceHostedService"/> class.
    /// </summary>
    /// <param name="repository">The task repository.</param>
    /// <param name="logger">The logger instance.</param>
    /// <param name="storageDescriptor">Optional storage descriptor used to skip redundant shutdown flushes.</param>
    public TodoPersistenceHostedService(
        ITodoRepository repository,
        ILogger<TodoPersistenceHostedService> logger,
        TodoStorageDescriptor? storageDescriptor = null)
    {
        _repository = repository;
        _logger = logger;
        _storageDescriptor = storageDescriptor;
    }

    /// <inheritdoc />
    public Task StartingAsync(CancellationToken cancellationToken) =>
        cancellationToken.IsCancellationRequested
            ? Task.FromCanceled(cancellationToken)
            : Task.CompletedTask;

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Initializing tasks from persistent storage on service startup...");
        await _repository.LoadAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task StartedAsync(CancellationToken cancellationToken) =>
        cancellationToken.IsCancellationRequested
            ? Task.FromCanceled(cancellationToken)
            : Task.CompletedTask;

    /// <inheritdoc />
    public Task StoppingAsync(CancellationToken cancellationToken) =>
        cancellationToken.IsCancellationRequested
            ? Task.FromCanceled(cancellationToken)
            : Task.CompletedTask;

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_storageDescriptor is { Persistent: false } or { Shared: true })
        {
            return;
        }

        // StopAsync runs after the server has drained in-flight requests. Use an independent
        // bounded timeout rather than the already-expiring host token so the final flush can
        // complete without hanging indefinitely before container SIGKILL.
        _logger.LogInformation("Application host is stopping. Persisting final tasks to storage in StopAsync...");
        using var persistenceCts = new CancellationTokenSource(ShutdownPersistenceTimeout);
        await SaveSafeAsync(persistenceCts.Token);
    }

    /// <inheritdoc />
    public Task StoppedAsync(CancellationToken cancellationToken) =>
        cancellationToken.IsCancellationRequested
            ? Task.FromCanceled(cancellationToken)
            : Task.CompletedTask;

    private async Task SaveSafeAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _repository.SaveAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while persisting tasks during application shutdown.");
        }
    }
}
