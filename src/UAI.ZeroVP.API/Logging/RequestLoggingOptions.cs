namespace UAI.ZeroVP.API.Logging;

/// <summary>HTTP request logging options (section <c>RequestLogging</c>).</summary>
public sealed class RequestLoggingOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "RequestLogging";

    /// <summary>
    /// Path prefixes excluded from request logging (matched by leading path segments).
    /// The default in <c>appsettings.json</c> skips <c>/health</c>, which Docker's
    /// <c>HEALTHCHECK</c> hits every few seconds and would otherwise flood the log.
    /// </summary>
    public List<string> ExcludedPaths { get; set; } = [];
}
