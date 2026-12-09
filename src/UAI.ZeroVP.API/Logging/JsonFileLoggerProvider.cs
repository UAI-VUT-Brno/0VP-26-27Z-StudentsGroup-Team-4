using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading.Channels;

namespace UAI.ZeroVP.API.Logging;

/// <summary>
/// Logger provider that writes entries as JSON Lines into daily log files.
/// <para>
/// Disk I/O is handled by a single background worker: requests only enqueue a formatted line
/// and return immediately, so a slow disk never stalls the API. On application shutdown
/// (<see cref="Dispose"/> or <see cref="DisposeAsync"/>), the queue is drained so even the final
/// <c>ApplicationStopped</c> event is persisted.
/// </para>
/// <para>
/// Write failures (full disk, missing permissions) never crash the application -
/// they are written to stderr and writing is retried with bounded backoff.
/// </para>
/// <para>
/// When the queue is full (the disk cannot keep up), new entries are dropped so requests do not wait.
/// Dropped entries are counted (<see cref="DroppedCount"/>). After the next written batch, a
/// <c>LogEntriesDropped</c> warning with the count is written both to the log file and to stderr
/// so gaps in the log are never silent.
/// </para>
/// </summary>
[ProviderAlias("JsonFile")]
public sealed class JsonFileLoggerProvider : ILoggerProvider, IAsyncDisposable
{
    private const string Category = "UAI.ZeroVP.API.Logging.JsonFileLoggerProvider";
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(5);
    private const int InitialRetryDelayMilliseconds = 100;
    private const int MaximumRetryDelayMilliseconds = 1_000;
    private const int MaxShutdownRetryAttempts = 3;

    private readonly FileLoggingOptions _options;
    private readonly string _directory;
    private readonly string _filePrefix;
    private readonly TimeProvider _timeProvider;
    private readonly Func<string, StreamWriter>? _writerFactory;
    private readonly Channel<string> _queue;
    private readonly Task _writerTask;
    private int _disposed;
    private long _droppedCount;
    private long _unreportedDropCount;

    /// <summary>Creates the provider and starts the background writer task.</summary>
    /// <param name="options">File logging options.</param>
    /// <param name="contentRootPath">Base path for a relative log directory.</param>
    /// <param name="timeProvider">Time source; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="instanceId">
    /// Instance ID. Included in the file name only when <see cref="FileLoggingOptions.IncludeInstanceId"/> is enabled.
    /// </param>
    public JsonFileLoggerProvider(
        FileLoggingOptions options,
        string contentRootPath,
        TimeProvider? timeProvider = null,
        string? instanceId = null)
        : this(options, contentRootPath, timeProvider, instanceId, writerFactory: null)
    {
    }

    internal JsonFileLoggerProvider(
        FileLoggingOptions options,
        string contentRootPath,
        TimeProvider? timeProvider,
        string? instanceId,
        Func<string, StreamWriter>? writerFactory)
    {
        _options = options;
        _directory = Path.GetFullPath(options.Directory, contentRootPath);
        _filePrefix = LogFileNaming.BuildPrefix(options.FileNamePrefix, instanceId, options.IncludeInstanceId);
        _timeProvider = timeProvider ?? TimeProvider.System;
        _writerFactory = writerFactory;

        // DropWrite: when full, the new entry is dropped yet TryWrite still returns true.
        // Drops are therefore tracked via the itemDropped callback.
        _queue = Channel.CreateBounded<string>(
            new BoundedChannelOptions(Math.Max(1, options.QueueCapacity))
            {
                SingleReader = true,
                FullMode = BoundedChannelFullMode.DropWrite
            },
            itemDropped: _ => OnItemDropped());

        _writerTask = Task.Run(WriteLoopAsync);
    }

    /// <inheritdoc />
    public ILogger CreateLogger(string categoryName) => new JsonFileLogger(categoryName, this);

    /// <inheritdoc />
    public void Dispose()
    {
        CompleteQueue();

        var finished = true;

        try
        {
            finished = _writerTask.Wait(ShutdownTimeout);
        }
        catch (AggregateException)
        {
            // Writer failure was already reported to stderr.
        }

        if (!finished)
        {
            Console.Error.WriteLine(
                $"[JsonFileLogger] Flushing remaining queued entries did not finish within {ShutdownTimeout.TotalSeconds:0} s; remaining entries may have been lost.");
        }

        ReportUnwrittenDrops();
    }

    /// <summary>Completes the queue and asynchronously waits for queued entries to be flushed within the shutdown timeout.</summary>
    public async ValueTask DisposeAsync()
    {
        CompleteQueue();

        try
        {
            await _writerTask.WaitAsync(ShutdownTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            Console.Error.WriteLine(
                $"[JsonFileLogger] Flushing remaining queued entries did not finish within {ShutdownTimeout.TotalSeconds:0} s; remaining entries may have been lost.");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Writer failure was already reported to stderr.
        }

        ReportUnwrittenDrops();
    }

    /// <summary>Total number of entries dropped due to a full queue.</summary>
    public long DroppedCount => Interlocked.Read(ref _droppedCount);

    internal TimeProvider Clock => _timeProvider;

    // A full queue drops this new entry (counted in OnItemDropped). After Dispose the channel is
    // completed and the entry is silently discarded.
    internal void Enqueue(string line) => _queue.Writer.TryWrite(line);

    private void OnItemDropped()
    {
        Interlocked.Increment(ref _droppedCount);
        Interlocked.Increment(ref _unreportedDropCount);
    }

    private void CompleteQueue()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _queue.Writer.TryComplete();
        }
    }

    private void ReportUnwrittenDrops()
    {
        var unreported = Interlocked.Exchange(ref _unreportedDropCount, 0);
        if (unreported > 0)
        {
            Console.Error.WriteLine(DropMessage(unreported));
        }
    }

    private async Task WriteLoopAsync()
    {
        StreamWriter? writer = null;
        string? currentPath = null;
        var pending = new List<string>();
        var retryDelayMilliseconds = InitialRetryDelayMilliseconds;
        var shutdownRetryAttempts = 0;
        long? shutdownStartedTimestamp = null;

        try
        {
            while (true)
            {
                if (pending.Count == 0)
                {
                    var maxBatch = Math.Max(1, _options.QueueCapacity);
                    while (pending.Count < maxBatch && _queue.Reader.TryRead(out var queuedLine))
                    {
                        pending.Add(queuedLine);
                    }

                    if (pending.Count == 0)
                    {
                        if (!await _queue.Reader.WaitToReadAsync().ConfigureAwait(false))
                        {
                            break;
                        }

                        continue;
                    }
                }

                try
                {
                    var unconfirmedCount = 0;

                    while (unconfirmedCount < pending.Count)
                    {
                        var path = GetFilePath();

                        // New day (or first entry): flush confirmed lines on the previous file, roll over, and enforce retention.
                        if (writer is null || !string.Equals(path, currentPath, StringComparison.Ordinal))
                        {
                            if (writer is not null)
                            {
                                await writer.FlushAsync().ConfigureAwait(false);
                                if (unconfirmedCount > 0)
                                {
                                    pending.RemoveRange(0, unconfirmedCount);
                                    unconfirmedCount = 0;
                                }

                                await writer.DisposeAsync().ConfigureAwait(false);
                                writer = null;
                            }

                            writer = (_writerFactory ?? OpenWriter)(path);
                            currentPath = path;
                            ApplyRetention();
                        }

                        await writer.WriteLineAsync(pending[unconfirmedCount].AsMemory()).ConfigureAwait(false);
                        unconfirmedCount++;
                    }

                    if (writer is not null)
                    {
                        // Flush once per batch and remove from pending only after the flush succeeds.
                        await writer.FlushAsync().ConfigureAwait(false);
                        if (unconfirmedCount > 0)
                        {
                            pending.RemoveRange(0, unconfirmedCount);
                        }

                        await ReportDropsAsync(writer).ConfigureAwait(false);
                    }

                    retryDelayMilliseconds = InitialRetryDelayMilliseconds;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    ReportFailure(exception);
                    await CloseWriterAsync(writer).ConfigureAwait(false);
                    writer = null;
                    currentPath = null;

                    if (Volatile.Read(ref _disposed) == 1)
                    {
                        shutdownStartedTimestamp ??= Stopwatch.GetTimestamp();
                        shutdownRetryAttempts++;
                        if (shutdownRetryAttempts >= MaxShutdownRetryAttempts ||
                            Stopwatch.GetElapsedTime(shutdownStartedTimestamp.Value) >= ShutdownTimeout)
                        {
                            break;
                        }
                    }

                    var delayMilliseconds = Volatile.Read(ref _disposed) == 1
                        ? InitialRetryDelayMilliseconds
                        : retryDelayMilliseconds;

                    await Task.Delay(delayMilliseconds).ConfigureAwait(false);
                    retryDelayMilliseconds = Math.Min(retryDelayMilliseconds * 2, MaximumRetryDelayMilliseconds);
                }
            }
        }
        finally
        {
            try
            {
                if (writer is not null)
                {
                    await ReportDropsAsync(writer).ConfigureAwait(false);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                ReportFailure(exception);
            }

            await CloseWriterAsync(writer).ConfigureAwait(false);

            if (pending.Count > 0)
            {
                Console.Error.WriteLine(
                    $"[JsonFileLogger] Discarded {pending.Count} queued entries after persistent write failures during shutdown.");
            }
        }
    }

    // Writes a warning to the log file (and stderr) about entries dropped since the last report.
    // If no file is open yet, the count waits for the next batch or is reported by Dispose to stderr.
    private async Task ReportDropsAsync(StreamWriter? writer)
    {
        if (writer is null)
        {
            return;
        }

        var dropped = Interlocked.Exchange(ref _unreportedDropCount, 0);
        if (dropped == 0)
        {
            return;
        }

        var message = DropMessage(dropped);
        KeyValuePair<string, object?>[] state = [new("DroppedCount", dropped)];

        var line = JsonLogEntryFormatter.Format(
            _timeProvider.GetUtcNow(),
            Category,
            LogLevel.Warning,
            LogEvents.LogEntriesDropped,
            state,
            exception: null,
            message);

        try
        {
            await writer.WriteLineAsync(line.AsMemory()).ConfigureAwait(false);
            await writer.FlushAsync().ConfigureAwait(false);
        }
        catch
        {
            Interlocked.Add(ref _unreportedDropCount, dropped);
            throw;
        }

        Console.Error.WriteLine(message);
    }

    private static string DropMessage(long dropped) => string.Create(
        CultureInfo.InvariantCulture,
        $"[JsonFileLogger] File log queue was full; dropped {dropped} entries.");

    private string GetFilePath()
    {
        return Path.Combine(_directory, LogFileNaming.BuildFileName(_filePrefix, _timeProvider.GetUtcNow()));
    }

    private StreamWriter OpenWriter(string path)
    {
        Directory.CreateDirectory(_directory);

        // FileShare.ReadWrite: allows reading the file (tail -f, editor) while the app is running.
        var stream = new FileStream(
            path,
            FileMode.Append,
            FileAccess.Write,
            FileShare.ReadWrite,
            bufferSize: 4096,
            FileOptions.Asynchronous);

        return new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
        {
            NewLine = "\n" // consistent line endings on Windows and inside Linux containers
        };
    }

    private void ApplyRetention()
    {
        if (_options.RetainedFileCount <= 0)
        {
            return;
        }

        try
        {
            // The file name uses yyyyMMdd, so lexicographical order matches chronological order.
            // Filtering by the exact pattern ensures an instance never deletes another instance's logs
            // (a wildcard like "zerovp-api-*.log" would also match "zerovp-api-2-20261007.log").
            var obsolete = new DirectoryInfo(_directory)
                .GetFiles($"{_filePrefix}-*.log")
                .Where(file => LogFileNaming.IsLogFileName(file.Name, _filePrefix))
                .OrderByDescending(file => file.Name, StringComparer.Ordinal)
                .Skip(_options.RetainedFileCount);

            foreach (var file in obsolete)
            {
                try
                {
                    file.Delete();
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // File is open elsewhere or read-only - it will be tried again on the next rollover,
                    // and the remaining old files are still processed.
                }
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            ReportFailure(exception);
        }
    }

    private static async Task CloseWriterAsync(StreamWriter? writer)
    {
        if (writer is null)
        {
            return;
        }

        try
        {
            await writer.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            ReportFailure(exception);
        }
    }

    private static void ReportFailure(Exception exception) =>
        Console.Error.WriteLine($"[JsonFileLogger] Writing to the log file failed: {exception.GetType().Name}: {exception.Message}");
}

/// <summary>Single-category logger; formats the entry and forwards it to the provider.</summary>
internal sealed class JsonFileLogger : ILogger
{
    private readonly string _category;
    private readonly JsonFileLoggerProvider _provider;

    public JsonFileLogger(string category, JsonFileLoggerProvider provider)
    {
        _category = category;
        _provider = provider;
    }

    // Scopes are not written to the file - all needed metadata is directly on the entry.
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel))
        {
            return;
        }

        try
        {
            var line = JsonLogEntryFormatter.Format(
                _provider.Clock.GetUtcNow(),
                _category,
                logLevel,
                eventId,
                state,
                exception,
                formatter(state, exception));

            _provider.Enqueue(line);
        }
        catch (Exception)
        {
            // Logging must never crash the application because of a malformed entry.
        }
    }
}
