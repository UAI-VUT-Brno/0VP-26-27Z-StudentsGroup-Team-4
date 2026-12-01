using System.Globalization;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace UAI.ZeroVP.API.Logging;

/// <summary>
/// Logger provider that writes entries as JSON Lines into daily log files.
/// <para>
/// Disk I/O is handled by a single background worker: requests only enqueue a formatted line
/// and return immediately, so a slow disk never stalls the API. On application shutdown
/// (<see cref="Dispose"/>), the queue is drained so even the final <c>ApplicationStopped</c>
/// event is persisted.
/// </para>
/// <para>
/// Write failures (full disk, missing permissions) never crash the application -
/// they are written to stderr and writing is retried on the next batch.
/// </para>
/// <para>
/// When the queue is full (the disk cannot keep up), new entries are dropped so requests do not wait.
/// Dropped entries are counted (<see cref="DroppedCount"/>). After the next written batch, a
/// <c>LogEntriesDropped</c> warning with the count is written both to the log file and to stderr
/// so gaps in the log are never silent.
/// </para>
/// </summary>
[ProviderAlias("JsonFile")]
public sealed class JsonFileLoggerProvider : ILoggerProvider
{
    private const string Category = "UAI.ZeroVP.API.Logging.JsonFileLoggerProvider";
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(5);

    private readonly FileLoggingOptions _options;
    private readonly string _directory;
    private readonly string _filePrefix;
    private readonly TimeProvider _timeProvider;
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
    {
        _options = options;
        _directory = Path.GetFullPath(options.Directory, contentRootPath);
        _filePrefix = LogFileNaming.BuildPrefix(options.FileNamePrefix, instanceId, options.IncludeInstanceId);
        _timeProvider = timeProvider ?? TimeProvider.System;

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
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        // Complete the channel and wait for the writer to flush remaining entries and close the file.
        _queue.Writer.TryComplete();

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

        // Dropped entries that the writer did not manage to report to the file.
        var unreported = Interlocked.Exchange(ref _unreportedDropCount, 0);
        if (unreported > 0)
        {
            Console.Error.WriteLine(DropMessage(unreported));
        }
    }

    /// <summary>Total number of entries dropped due to a full queue.</summary>
    public long DroppedCount => Interlocked.Read(ref _droppedCount);

    internal TimeProvider Clock => _timeProvider;

    // Returns false only after the channel is completed on Dispose (shutdown), not when full.
    internal void Enqueue(string line) => _queue.Writer.TryWrite(line);

    private void OnItemDropped()
    {
        Interlocked.Increment(ref _droppedCount);
        Interlocked.Increment(ref _unreportedDropCount);
    }

    private async Task WriteLoopAsync()
    {
        StreamWriter? writer = null;
        string? currentPath = null;

        try
        {
            while (await _queue.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                try
                {
                    while (_queue.Reader.TryRead(out var line))
                    {
                        var path = GetFilePath();

                        // New day (or first entry): roll over to a new file and enforce retention.
                        if (!string.Equals(path, currentPath, StringComparison.Ordinal))
                        {
                            writer?.Dispose();
                            writer = null;
                            writer = OpenWriter(path);
                            currentPath = path;
                            ApplyRetention();
                        }

                        writer!.WriteLine(line);
                    }

                    ReportDrops(writer);

                    // Flush once per batch so entries reach disk immediately rather than on file close.
                    writer?.Flush();
                }
                catch (Exception exception)
                {
                    ReportFailure(exception);
                    writer?.Dispose();
                    writer = null;
                    currentPath = null; // next batch will try to reopen the file
                }
            }
        }
        finally
        {
            try
            {
                ReportDrops(writer);
                writer?.Flush();
            }
            catch (Exception exception)
            {
                ReportFailure(exception);
            }

            writer?.Dispose();
        }
    }

    // Writes a warning to the log file (and stderr) about entries dropped since the last report.
    // If no file is open yet, the count waits for the next batch or is reported by Dispose to stderr.
    private void ReportDrops(StreamWriter? writer)
    {
        if (writer is null || Interlocked.Read(ref _unreportedDropCount) == 0)
        {
            return;
        }

        var dropped = Interlocked.Exchange(ref _unreportedDropCount, 0);
        if (dropped == 0)
        {
            return;
        }

        var message = DropMessage(dropped);
        var state = new StructuredLogState(message).With("DroppedCount", dropped);

        writer.WriteLine(JsonLogEntryFormatter.Format(
            _timeProvider.GetUtcNow(),
            Category,
            LogLevel.Warning,
            LogEvents.LogEntriesDropped,
            state,
            exception: null,
            message));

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
        var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);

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
                catch (IOException)
                {
                    // File is currently open elsewhere - it will be deleted on the next rollover.
                }
            }
        }
        catch (Exception exception)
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
