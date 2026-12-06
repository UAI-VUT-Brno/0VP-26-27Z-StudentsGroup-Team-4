using Microsoft.Extensions.Diagnostics.HealthChecks;
using UAI.ZeroVP.Data.Persistence;

namespace UAI.ZeroVP.API.HealthChecks;

/// <summary>Checks that the configured JSON persistence directory can be written to.</summary>
public sealed class JsonPersistenceDirectoryHealthCheck : IHealthCheck
{
    private static readonly byte[] ProbePayload = [0];

    private readonly JsonPersistenceOptions _options;

    /// <summary>Creates the health check with the configured persistence options.</summary>
    /// <param name="options">JSON persistence configuration.</param>
    public JsonPersistenceDirectoryHealthCheck(JsonPersistenceOptions options)
    {
        _options = options;
    }

    /// <inheritdoc />
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!_options.Enabled)
        {
            return HealthCheckResult.Healthy("JSON persistence is disabled.");
        }

        try
        {
            var filePath = Path.GetFullPath(_options.FilePath);
            var directoryPath = Path.GetDirectoryName(filePath);
            if (string.IsNullOrEmpty(directoryPath))
            {
                return HealthCheckResult.Unhealthy("JSON persistence directory is not accessible.");
            }

            Directory.CreateDirectory(directoryPath);
            var probePath = Path.Combine(directoryPath, $".json-persistence-health-{Guid.NewGuid():N}.tmp");

            await using var stream = new FileStream(
                probePath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 1,
                FileOptions.Asynchronous | FileOptions.DeleteOnClose);

            await stream.WriteAsync(ProbePayload.AsMemory(), cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);

            return HealthCheckResult.Healthy("JSON persistence directory is accessible.");
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            return HealthCheckResult.Unhealthy("JSON persistence directory is not accessible.", exception);
        }
    }
}
