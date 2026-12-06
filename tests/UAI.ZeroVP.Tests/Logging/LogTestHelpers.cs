using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using UAI.ZeroVP.API.Logging;
using System.IO;
using System.Collections.Generic;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;

namespace UAI.ZeroVP.Tests.Logging;

/// <summary>A temporary directory that is deleted after the test.</summary>
internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        FullPath = Path.Combine(Path.GetTempPath(), "zerovp-logtests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(FullPath);
    }

    public string FullPath { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(FullPath, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>A clock controlled by the test, allowing it to "skip" to the next day.</summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    private readonly object _lock = new();
    private DateTimeOffset _now;

    public ManualTimeProvider(DateTimeOffset start) => _now = start;

    public void Set(DateTimeOffset now)
    {
        lock (_lock)
        {
            _now = now;
        }
    }

    public override DateTimeOffset GetUtcNow()
    {
        lock (_lock)
        {
            return _now;
        }
    }
}

/// <summary>
/// A real file log provider in a temporary directory, plus a logger factory.
/// <see cref="Flush"/> closes the provider (flushing its queue) and returns the written entries.
/// </summary>
internal sealed class LogHarness : IDisposable
{
    private readonly TempDir _temp = new();
    private readonly LoggerFactory _factory;

    public LogHarness(Action<FileLoggingOptions>? configure = null, TimeProvider? time = null)
    {
        var options = new FileLoggingOptions { Directory = _temp.FullPath };
        configure?.Invoke(options);

        Provider = new JsonFileLoggerProvider(options, _temp.FullPath, time);
        _factory = new LoggerFactory(new ILoggerProvider[] { Provider });
    }

    public string Dir => _temp.FullPath;

    public JsonFileLoggerProvider Provider { get; }

    /// <summary>Contents of all files after the most recent <see cref="Flush"/>.</summary>
    public string RawText { get; private set; } = string.Empty;

    public ILogger CreateLogger(string category) => _factory.CreateLogger(category);

    public ILogger<T> Logger<T>() => _factory.CreateLogger<T>();

    public List<JsonElement> Flush()
    {
        _factory.Dispose();
        Provider.Dispose();

        RawText = LogFiles.ReadRawText(Dir);
        return LogFiles.ReadEntries(Dir);
    }

    public void Dispose()
    {
        _factory.Dispose();
        Provider.Dispose();
        _temp.Dispose();
    }
}

/// <summary>Reads and inspects log files in tests.</summary>
internal static class LogFiles
{
    public static string[] ReadLines(string path)
    {
        // FileShare.ReadWrite: the file may still be open by the writer.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    public static string ReadRawText(string dir) =>
        string.Concat(LogFilePaths(dir).Select(path => string.Join('\n', ReadLines(path)) + "\n"));

    public static List<JsonElement> ReadEntries(string dir) =>
        LogFilePaths(dir)
            .SelectMany(ReadLines)
            .Select(line => JsonDocument.Parse(line).RootElement.Clone())
            .ToList();

    public static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 5000)
    {
        var stopwatch = Stopwatch.StartNew();

        while (!IsTrue(condition))
        {
            if (stopwatch.ElapsedMilliseconds > timeoutMs)
            {
                throw new TimeoutException("The condition was not met before the timeout.");
            }

            await Task.Delay(20);
        }
    }

    public static string? Str(this JsonElement entry, string name) => entry.GetProperty(name).GetString();

    public static int Id(this JsonElement entry) => entry.GetProperty("eventId").GetInt32();

    public static JsonElement Props(this JsonElement entry) => entry.GetProperty("properties");

    private static string[] LogFilePaths(string dir)
    {
        if (!Directory.Exists(dir))
        {
            return Array.Empty<string>();
        }

        var paths = Directory.GetFiles(dir, "zerovp-*.log");
        Array.Sort(paths, StringComparer.Ordinal);

        return paths;
    }

    private static bool IsTrue(Func<bool> condition)
    {
        try
        {
            return condition();
        }
        catch (IOException)
        {
            return false;
        }
    }
}

/// <summary>Extension methods for testing logging.</summary>
public static class LogTestHelpers
{
    /// <summary>
    /// Redirects the test server's file log to <paramref name="directory"/>, typically the
    /// <see cref="TempDir.FullPath"/> for the test class. Each class gets its own directory
    /// (so parallel tests do not overwrite each other's files), which is deleted after the test.
    /// The class must dispose the <c>WebApplicationFactory</c> first (flushing the log queue and
    /// closing the file), and only then dispose <c>TempDir</c>.
    /// </summary>
    public static IWebHostBuilder RedirectLogsTo(this IWebHostBuilder builder, string directory)
    {
        return builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FileLogging:Directory"] = directory
            }));
    }
}
