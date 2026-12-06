using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using UAI.ZeroVP.API.Logging;

namespace UAI.ZeroVP.Tests.Logging;

/// <summary>Writes log entries to a file: fields, format, rotation, retention, and resilience.</summary>
public sealed class JsonFileLoggerProviderTests
{
    [Fact]
    public void Entry_ContainsAllRequiredFields()
    {
        using var harness = new LogHarness();
        var id = Guid.NewGuid();

        harness.CreateLogger("Test.Category")
            .LogInformation(LogEvents.TodoCreated, "Created task {TodoId} ({Title}).", id, "Write Dockerfile");

        var entry = Assert.Single(harness.Flush());

        // Date and time.
        var timestamp = entry.Str("timestamp")!;
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$", timestamp);
        var parsed = DateTimeOffset.Parse(timestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
        Assert.InRange((DateTimeOffset.UtcNow - parsed).Duration(), TimeSpan.Zero, TimeSpan.FromMinutes(1));

        // Event identity, result, and error.
        Assert.Equal("Information", entry.Str("level"));
        Assert.Equal(3000, entry.Id());
        Assert.Equal("TodoCreated", entry.Str("event"));
        Assert.Equal("Success", entry.Str("result"));
        Assert.Equal(JsonValueKind.Null, entry.GetProperty("error").ValueKind);

        // Message and additional properties.
        Assert.Equal($"Created task {id} (Write Dockerfile).", entry.Str("message"));
        Assert.Equal("Test.Category", entry.Str("category"));
        Assert.Equal(id.ToString(), entry.Props().GetProperty("TodoId").GetString());
        Assert.Equal("Write Dockerfile", entry.Props().GetProperty("Title").GetString());
    }

    [Fact]
    public void Entry_KeepsDiacriticsReadableInFile()
    {
        using var harness = new LogHarness();

        harness.CreateLogger("T").LogInformation("A café crème brûlée");
        harness.Flush();

        Assert.Contains("A café crème brûlée", harness.RawText);
        Assert.DoesNotContain("\\u", harness.RawText);
    }

    [Fact]
    public void Entry_WithoutEventId_HasIdZeroAndNullEvent()
    {
        using var harness = new LogHarness();

        harness.CreateLogger("T").LogInformation("without an identifier");

        var entry = Assert.Single(harness.Flush());
        Assert.Equal(0, entry.Id());
        Assert.Equal(JsonValueKind.Null, entry.GetProperty("event").ValueKind);
    }

    [Theory]
    [InlineData(LogLevel.Information, "Success")]
    [InlineData(LogLevel.Warning, "Success")]
    [InlineData(LogLevel.Error, "Failure")]
    [InlineData(LogLevel.Critical, "Failure")]
    public void Result_IsDerivedFromLevel_WhenEventDoesNotSpecifyIt(LogLevel level, string expectedResult)
    {
        using var harness = new LogHarness();

        harness.CreateLogger("T").Log(level, "message");

        var entry = Assert.Single(harness.Flush());
        Assert.Equal(expectedResult, entry.Str("result"));
    }

    [Fact]
    public void Exception_IsWrittenAsErrorSummaryAndFullStackTrace()
    {
        using var harness = new LogHarness();
        Exception exception;
        try
        {
            throw new InvalidOperationException("boom");
        }
        catch (InvalidOperationException caught)
        {
            exception = caught;
        }

        harness.CreateLogger("T").LogError(LogEvents.RequestFailed, exception, "Failed");

        var entry = Assert.Single(harness.Flush());
        Assert.Equal("Failure", entry.Str("result"));
        Assert.Equal("InvalidOperationException: boom", entry.Str("error"));
        Assert.Contains("System.InvalidOperationException: boom", entry.Str("exception"));
        Assert.Contains(nameof(Exception_IsWrittenAsErrorSummaryAndFullStackTrace), entry.Str("exception"));
    }

    [Fact]
    public void ResultAndError_FromTemplate_AreLiftedToTopLevel()
    {
        using var harness = new LogHarness();

        harness.CreateLogger("T").LogWarning("Cancelled {Result} {Error}", "Cancelled", "Client disconnected");

        var entry = Assert.Single(harness.Flush());
        Assert.Equal("Cancelled", entry.Str("result"));
        Assert.Equal("Client disconnected", entry.Str("error"));
        Assert.False(entry.TryGetProperty("properties", out _), "Result and Error must not be repeated in properties.");
    }

    [Fact]
    public void NewlineInValue_CannotForgeAdditionalLogLine()
    {
        using var harness = new LogHarness();
        const string malicious = "/a\n{\"eventId\":9999,\"event\":\"Fake\"}";

        harness.CreateLogger("T").LogInformation("Cesta {Path}", malicious);

        var entry = Assert.Single(harness.Flush()); // One entry equals one line.
        Assert.Equal(malicious, entry.Props().GetProperty("Path").GetString());
        Assert.NotEqual(9999, entry.Id());
    }

    [Fact]
    public void Dispose_FlushesAllQueuedEntries_InOrder()
    {
        using var harness = new LogHarness();
        var logger = harness.CreateLogger("T");

        for (var i = 0; i < 500; i++)
        {
            logger.LogInformation("Log entry {N}", i);
        }

        var entries = harness.Flush();

        Assert.Equal(
            Enumerable.Range(0, 500),
            entries.Select(entry => entry.Props().GetProperty("N").GetInt32()));
    }

    [Fact]
    public async Task DisposeAsync_FlushesAllQueuedEntries()
    {
        using var temp = new TempDir();
        var provider = new JsonFileLoggerProvider(
            new FileLoggingOptions { Directory = temp.FullPath },
            temp.FullPath);
        var logger = provider.CreateLogger("Test.AsyncDispose");

        for (var index = 0; index < 100; index++)
        {
            logger.LogInformation("entry {Index}", index);
        }

        await provider.DisposeAsync();

        var entries = LogFiles.ReadEntries(temp.FullPath);
        Assert.Equal(100, entries.Count);
        Assert.Equal(Enumerable.Range(0, 100), entries.Select(entry => entry.Props().GetProperty("Index").GetInt32()));
    }

    [Fact]
    public void ParallelWriters_ProduceOnlyValidIntactLines()
    {
        using var harness = new LogHarness();
        var logger = harness.CreateLogger("T");

        Parallel.For(0, 1600, i => logger.LogInformation(LogEvents.RequestCompleted, "Log entry {N}", i));

        var entries = harness.Flush(); // ReadEntries would throw JsonException if a line were malformed.

        Assert.Equal(1600, entries.Count);
        Assert.Equal(1600, entries.Select(entry => entry.Props().GetProperty("N").GetInt32()).Distinct().Count());
    }

    [Fact]
    public async Task NewUtcDay_StartsNewFile_AndTimestampComesFromClock()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 10, 7, 23, 59, 0, TimeSpan.Zero));
        using var harness = new LogHarness(time: clock);
        var logger = harness.CreateLogger("T");
        var day1 = Path.Combine(harness.Dir, "zerovp-20261007.log");

        logger.LogInformation("first");
        await LogFiles.WaitUntilAsync(() => File.Exists(day1) && LogFiles.ReadLines(day1).Length == 1);

        clock.Set(new DateTimeOffset(2026, 10, 8, 0, 1, 0, TimeSpan.Zero));
        logger.LogInformation("second");
        harness.Flush();

        var names = Directory.GetFiles(harness.Dir).Select(file => Path.GetFileName(file)!).OrderBy(name => name).ToArray();
        Assert.Equal(new[] { "zerovp-20261007.log", "zerovp-20261008.log" }, names);

        var first = Assert.Single(LogFiles.ReadLines(day1).Select(line => JsonDocument.Parse(line).RootElement));
        Assert.Equal("2026-10-07T23:59:00.000Z", first.Str("timestamp"));
    }

    [Fact]
    public void Retention_KeepsNewestFiles_AndLeavesForeignFilesAlone()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 10, 7, 12, 0, 0, TimeSpan.Zero));
        using var harness = new LogHarness(options => options.RetainedFileCount = 2, clock);

        foreach (var day in new[] { "20260101", "20260102", "20260103", "20260104", "20260105" })
        {
            File.WriteAllText(Path.Combine(harness.Dir, $"zerovp-{day}.log"), "{}\n");
        }

        File.WriteAllText(Path.Combine(harness.Dir, "other.log"), "foreign file");

        harness.CreateLogger("T").LogInformation("dnes");
        harness.Flush();

        var names = Directory.GetFiles(harness.Dir).Select(file => Path.GetFileName(file)!).OrderBy(name => name).ToArray();
        Assert.Equal(new[] { "other.log", "zerovp-20260105.log", "zerovp-20261007.log" }, names);
    }

    [Fact]
    public void UnwritableDirectory_NeverThrowsIntoTheApplication()
    {
        using var temp = new TempDir();
        var blocker = Path.Combine(temp.FullPath, "blocker");
        File.WriteAllText(blocker, "file instead of a directory");
        var options = new FileLoggingOptions { Directory = Path.Combine(blocker, "logs") };

        var exception = Record.Exception(() =>
        {
            using var provider = new JsonFileLoggerProvider(options, temp.FullPath);
            provider.CreateLogger("T").LogInformation("cannot write");
        });

        Assert.Null(exception);
    }

    [Fact]
    public async Task WriterOpenFailure_RetainsDequeuedEntriesUntilRetrySucceeds()
    {
        using var temp = new TempDir();
        var blocker = Path.Combine(temp.FullPath, "blocker");
        File.WriteAllText(blocker, "file blocking the log directory");
        var clock = new RetryObservingTimeProvider(DateTimeOffset.UtcNow);
        var provider = new JsonFileLoggerProvider(
            new FileLoggingOptions { Directory = Path.Combine(blocker, "logs") },
            temp.FullPath,
            clock);
        var logger = provider.CreateLogger("Test.OpenRetry");

        logger.LogInformation("retained {Index}", 1);
        logger.LogInformation("retained {Index}", 2);

        await clock.SecondWriterAttempt.WaitAsync(TimeSpan.FromSeconds(5));
        File.Delete(blocker);
        Directory.CreateDirectory(blocker);
        clock.ReleaseSecondWriterAttempt();
        await provider.DisposeAsync();

        var entries = LogFiles.ReadEntries(Path.Combine(blocker, "logs"));
        Assert.Equal(new[] { 1, 2 }, entries.Select(entry => entry.Props().GetProperty("Index").GetInt32()));
    }

    private sealed class RetryObservingTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _now;
        private readonly int _testThreadId = Environment.CurrentManagedThreadId;
        private readonly TaskCompletionSource<bool> _secondWriterAttempt = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ManualResetEventSlim _releaseSecondWriterAttempt = new(initialState: false);
        private int _writerAttempts;

        public RetryObservingTimeProvider(DateTimeOffset now) => _now = now;

        public Task SecondWriterAttempt => _secondWriterAttempt.Task;

        public void ReleaseSecondWriterAttempt() => _releaseSecondWriterAttempt.Set();

        public override DateTimeOffset GetUtcNow()
        {
            if (Environment.CurrentManagedThreadId != _testThreadId &&
                Interlocked.Increment(ref _writerAttempts) == 2)
            {
                _secondWriterAttempt.TrySetResult(true);
                _releaseSecondWriterAttempt.Wait();
            }

            return _now;
        }
    }

    [Fact]
    public async Task DisposeAsync_CompletesWithinShutdownTimeout_WhenDirectoryIsUnwritable()
    {
        using var temp = new TempDir();
        var blocker = Path.Combine(temp.FullPath, "blocker");
        File.WriteAllText(blocker, "blocking-file");
        var options = new FileLoggingOptions { Directory = Path.Combine(blocker, "logs") };

        await using var provider = new JsonFileLoggerProvider(options, temp.FullPath);
        provider.CreateLogger("T").LogInformation("cannot write");

        await provider.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task FlushFailure_RetainsPendingEntries_AndWritesThemOnRetry()
    {
        using var temp = new TempDir();
        var options = new FileLoggingOptions { Directory = temp.FullPath };
        var attempts = 0;

        var provider = new JsonFileLoggerProvider(
            options,
            temp.FullPath,
            timeProvider: null,
            instanceId: null,
            writerFactory: path =>
            {
                if (Interlocked.Increment(ref attempts) == 1)
                {
                    return new StreamWriter(new FailingFlushStream(), new System.Text.UTF8Encoding(false))
                    {
                        NewLine = "\n"
                    };
                }

                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var stream = new FileStream(
                    path,
                    FileMode.Append,
                    FileAccess.Write,
                    FileShare.ReadWrite,
                    bufferSize: 4096,
                    FileOptions.Asynchronous);

                return new StreamWriter(stream, new System.Text.UTF8Encoding(false))
                {
                    NewLine = "\n"
                };
            });

        var logger = provider.CreateLogger("T");
        logger.LogInformation("first");
        logger.LogInformation("second");

        await provider.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(attempts >= 2);
        var entries = LogFiles.ReadEntries(temp.FullPath);
        Assert.Equal(2, entries.Count);
        Assert.Equal("first", entries[0].GetProperty("message").GetString());
        Assert.Equal("second", entries[1].GetProperty("message").GetString());
    }

    [Fact]
    public async Task WriteLoop_DoesNotSwallowOperationCanceledException()
    {
        using var temp = new TempDir();
        var options = new FileLoggingOptions { Directory = temp.FullPath };
        var provider = new JsonFileLoggerProvider(
            options,
            temp.FullPath,
            timeProvider: null,
            instanceId: null,
            writerFactory: _ => throw new OperationCanceledException("Simulated cancellation."));

        provider.CreateLogger("T").LogInformation("canceled");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await provider.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task PersistentWriteFailure_KeepsBacklogBoundedAndContinuesDropping()
    {
        using var temp = new TempDir();
        using var firstAttemptStarted = new ManualResetEventSlim(false);
        using var secondAttemptStarted = new ManualResetEventSlim(false);
        var attempts = 0;

        var options = new FileLoggingOptions
        {
            Directory = temp.FullPath,
            QueueCapacity = 2
        };

        var provider = new JsonFileLoggerProvider(
            options,
            temp.FullPath,
            timeProvider: null,
            instanceId: null,
            writerFactory: _ =>
            {
                var current = Interlocked.Increment(ref attempts);
                if (current == 1)
                {
                    firstAttemptStarted.Set();
                }
                else if (current == 2)
                {
                    secondAttemptStarted.Set();
                }

                throw new IOException("Simulated persistent disk failure.");
            });

        var logger = provider.CreateLogger("T");
        logger.LogInformation("seed");
        Assert.True(firstAttemptStarted.Wait(TimeSpan.FromSeconds(5)));

        for (var i = 0; i < 5; i++)
        {
            logger.LogInformation("burst-1-{Index}", i);
        }

        Assert.True(secondAttemptStarted.Wait(TimeSpan.FromSeconds(5)));

        for (var i = 0; i < 5; i++)
        {
            logger.LogInformation("burst-2-{Index}", i);
        }

        Assert.True(provider.DroppedCount >= 8);
        await provider.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
    }

    private sealed class FailingFlushStream : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => 0;
        public override long Position { get => 0; set => throw new NotSupportedException(); }

        public override void Flush() => throw new IOException("Simulated flush failure.");

        public override Task FlushAsync(CancellationToken cancellationToken) =>
            Task.FromException(new IOException("Simulated flush failure."));

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }
}
