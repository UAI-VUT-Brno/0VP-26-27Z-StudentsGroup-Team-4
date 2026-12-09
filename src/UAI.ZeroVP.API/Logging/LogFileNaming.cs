using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace UAI.ZeroVP.API.Logging;

/// <summary>
/// Rules for log file naming: <c>{prefix}-yyyyMMdd.log</c>, or
/// <c>{prefix}-{instanceId}-yyyyMMdd.log</c> when <see cref="FileLoggingOptions.IncludeInstanceId"/> is enabled.
/// Including the instance ID prevents concurrent instances from writing into the same file.
/// </summary>
public static class LogFileNaming
{
    // Longest name segment (the configured prefix or the instance ID) kept after sanitizing.
    private const int MaxSegmentLength = 80;

    /// <summary>
    /// Returns the file name prefix. The instance ID is appended only when
    /// <paramref name="includeInstanceId"/> is <c>true</c> and <paramref name="instanceId"/> is non-empty;
    /// otherwise the original prefix is preserved (single-instance behavior stays unchanged).
    /// </summary>
    public static string BuildPrefix(string prefix, string? instanceId, bool includeInstanceId)
    {
        // The prefix comes from configuration too: sanitizing it keeps path separators such as "../"
        // from placing log files outside the log directory.
        var safePrefix = Sanitize(prefix);
        if (!includeInstanceId || string.IsNullOrWhiteSpace(instanceId))
        {
            return safePrefix;
        }

        return $"{safePrefix}-{Sanitize(instanceId)}";
    }

    /// <summary>Builds the log file name for a given day (UTC date).</summary>
    public static string BuildFileName(string prefix, DateTimeOffset utcNow) =>
        $"{prefix}-{utcNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.log";

    /// <summary>
    /// Determines whether a file name is a daily log with the specified prefix. Unlike a wildcard
    /// like <c>{prefix}-*.log</c>, this will not confuse logs of instance <c>api</c> with
    /// <c>api-2</c>, ensuring retention never deletes another instance's files.
    /// </summary>
    public static bool IsLogFileName(string fileName, string prefix) =>
        Regex.IsMatch(
            fileName,
            "^" + Regex.Escape(prefix) + @"-\d{8}\.log$",
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));

    /// <summary>
    /// Replaces characters unsuitable for file names (slashes, colons, spaces, non-ASCII letters, ...)
    /// with underscores and truncates the result to <see cref="MaxSegmentLength"/> characters.
    /// </summary>
    public static string Sanitize(string value)
    {
        var builder = new StringBuilder(Math.Min(value.Length, MaxSegmentLength));

        foreach (var character in value.Trim())
        {
            if (builder.Length >= MaxSegmentLength)
            {
                break;
            }

            var allowed = character is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '-' or '_' or '.';
            builder.Append(allowed ? character : '_');
        }

        return builder.ToString();
    }
}
